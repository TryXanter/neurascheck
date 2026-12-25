"""NeurasCheck. Python 3.10+. Only the redeem endpoint is exposed."""
import argparse
import hashlib
import hmac
import re
import secrets
import sqlite3
import time
from contextlib import closing
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from datetime import datetime, timezone

DB = Path(__file__).resolve().with_name("private.sqlite3")
LOCAL = "http://127.0.0.1:8765"

def database():
    db = sqlite3.connect(DB, timeout=5)
    db.execute("""CREATE TABLE IF NOT EXISTS tickets(
        id TEXT PRIMARY KEY, token TEXT UNIQUE, expires INTEGER NOT NULL,
        digest TEXT, registered INTEGER)""")
    return db

def issue():
    token, ref = secrets.token_hex(16), secrets.token_hex(8)
    now = int(time.time())
    with closing(database()) as db, db:
        db.execute("DELETE FROM tickets WHERE expires<=? AND registered IS NULL", (now,))
        db.execute("INSERT INTO tickets(id,token,expires) VALUES (?,?,?)",
                   (ref, hashlib.sha256(token.encode()).hexdigest(), now+900))
    return ref, token

def redeem(data):
    if not re.fullmatch(rb"[0-9a-f]{32}\n[0-9a-f]{64}", data):
        return 400
    token, digest = data.split(b"\n")
    with closing(database()) as db, db:
        db.execute("BEGIN IMMEDIATE")
        now = int(time.time())
        changed = db.execute("""UPDATE tickets SET digest=?,registered=?,token=NULL
            WHERE token=? AND expires>? AND digest IS NULL""",
            (digest.decode(), now, hashlib.sha256(token).hexdigest(), now)).rowcount
    return 204 if changed else 409

def hash_file(path):
    digest = hashlib.sha256()
    with open(path,"rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest()

def verify(ref, path):
    with closing(database()) as db:
        row = db.execute("SELECT digest,registered FROM tickets WHERE id=?", (ref,)).fetchone()
    if not row or not row[0]:
        return False, "Нет регистрации для этого ID."
    if not hmac.compare_digest(row[0], hash_file(path)):
        return False, "Файл не совпадает с зарегистрированным SHA-256."
    return True, "SHA-256 совпадает. Регистрация " + datetime.fromtimestamp(row[1], timezone.utc).isoformat()

class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup()
        self.connection.settimeout(5)

    def log_message(self, *args):
        pass

    def do_POST(self):
        if self.path != "/v1/redeem":
            status = 404
        elif self.headers.get_all("Content-Length") != ["97"] or "Transfer-Encoding" in self.headers:
            status = 400
        else:
            try:
                status = redeem(self.rfile.read(97))
            except sqlite3.Error:
                status = 503
        self.send_response(status)
        self.send_header("Content-Length", "0")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()

def main():
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="action",required=True)
    commands.add_parser("serve")
    commands.add_parser("issue").add_argument("origin", nargs="?", default=LOCAL)
    check = commands.add_parser("verify")
    check.add_argument("id")
    check.add_argument("txt",type=Path)
    jar = commands.add_parser("jar")
    jar.add_argument("file",type=Path)
    jar.add_argument("label")
    jar.add_argument("catalog",type=Path)
    args = parser.parse_args()
    if args.action=="serve":
        with ThreadingHTTPServer(("127.0.0.1",8765),Handler) as server:
            print("NeurasCheck", LOCAL, flush=True)
            server.serve_forever()
    elif args.action=="issue":
        origin = args.origin.rstrip("/")
        if origin!=LOCAL and not re.fullmatch(r"https://[A-Za-z0-9.-]+(:[0-9]{1,5})?",origin):
            parser.error("Нужен HTTPS-адрес сервера без пути.")
        if len(origin)>60:
            parser.error("Адрес длиннее 60 символов.")
        ref, token = issue()
        print("ID модератора",ref)
        print("Игроку на 15 минут\n"+origin+"/v1/redeem#"+token)
    elif args.action=="verify":
        ok, message = verify(args.id,args.txt)
        print(message)
        return 0 if ok else 1
    else:
        if args.file.suffix.lower()!=".jar" or not args.label.strip() or len(args.label)>50 or not args.label.isprintable():
            parser.error("Укажите JAR и название до 50 символов.")
        digest = hash_file(args.file)
        if args.catalog.suffix.lower()!=".txt":
            parser.error("Нужен файл .txt")
        old = args.catalog.read_text(encoding="utf-8-sig") if args.catalog.exists() else ""
        if digest in old.lower():
            parser.error("Уже есть в базе.")
        entry = "\n"+digest+" "+args.label.strip()+"\n"
        if len((old+entry).encode("utf-8"))+3>2097152:
            parser.error("База больше 2 МиБ.")
        with args.catalog.open("a",encoding="utf-8",newline="\n") as f:
            f.write(entry)
        print("Добавлено",digest)

if __name__=="__main__":
    try:
        raise SystemExit(main())
    except KeyboardInterrupt:
        pass
    except (OSError, sqlite3.Error, UnicodeError) as error:
        raise SystemExit(str(error))
