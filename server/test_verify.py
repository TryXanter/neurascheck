from pathlib import Path
import tempfile, threading, shutil, subprocess, zipfile, sys
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
import verify as v

def run(root):
    v.DB=root/"test.sqlite3"
    ref, token=v.issue()
    body=(token+"\n"+"d"*64).encode()
    assert v.redeem(b"invalid")==400
    with ThreadPoolExecutor(4) as pool:
        assert sorted(pool.map(v.redeem,[body]*4))==[204,409,409,409]
    ref,token=v.issue()
    with closing(v.database()) as db,db:
        db.execute("UPDATE tickets SET expires=0 WHERE id=?",(ref,))
    assert v.redeem((token+"\n"+"e"*64).encode())==409
    print("PASS invalid, concurrent, expired")
    exe=Path(__file__).resolve().parents[1]/"qa"/"checks.exe"
    if not exe.exists():
        print("Client integration requires source build.cmd test")
        return
    shutil.copy(exe,root)
    jar=root/"sample.jar"
    with zipfile.ZipFile(jar,"w") as archive:
        archive.writestr("fabric.mod.json",'{"id":"plainmod"}')
    subprocess.run([sys.executable,"-B",v.__file__,"jar",jar,"Test",root/"sha256.txt"],check=True)
    jar.rename(root/"renamed.jar")
    txt=root/"report.txt"
    ref,token=v.issue()
    with v.ThreadingHTTPServer(("127.0.0.1",0),v.Handler) as http:
        threading.Thread(target=http.serve_forever,daemon=True).start()
        try:
            url=f"http://127.0.0.1:{http.server_port}/v1/redeem#{token}"
            subprocess.run([root/"checks.exe","--receipt-test",url,txt],check=True,timeout=20)
        finally:
            http.shutdown()
    assert v.verify(ref,txt)[0]
    assert v.redeem((token+"\n"+"e"*64).encode())==409
    assert not v.verify("wrong",txt)[0]
    txt.write_bytes(txt.read_bytes()+b".")
    assert not v.verify(ref,txt)[0]
    print("PASS renamed JAR, C# HTTP, TXT, replay, wrong ID, changed file")

if __name__=="__main__":
    with tempfile.TemporaryDirectory() as temp:
        run(Path(temp))
