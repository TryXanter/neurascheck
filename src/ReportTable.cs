using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace NeurasSS
{
    // One sorted index per opened tab. Native controls request only the rows on screen.
    internal sealed class ReportTable<T>
    {
        private readonly ListView view;
        private readonly Func<ScanReport,IEnumerable<T>> ordered;
        private readonly Func<T,bool> forReview;
        private readonly Func<T,string,bool> contains;
        private readonly Func<T,ListViewItem> format;
        private ScanReport source;
        private List<T> all, visible;
        private string query;
        private bool filtered;
        private readonly Dictionary<int,ListViewItem> cache=new Dictionary<int,ListViewItem>();
        public int CachedRows { get { return cache.Count; } }
        public T At(int index) { return visible[index]; }

        public ReportTable(ListView list,Func<ScanReport,IEnumerable<T>> order,Func<T,bool> include,
                           Func<T,string,bool> text,Func<T,ListViewItem> makeRow)
        {
            view=list; ordered=order; forReview=include; contains=text; format=makeRow;
            view.RetrieveVirtualItem+=(s,e)=>{
                ListViewItem row;
                if(!cache.TryGetValue(e.ItemIndex,out row)) {
                    row=format(visible[e.ItemIndex]);
                    if(cache.Count>=128) cache.Clear();
                    cache.Add(e.ItemIndex,row);
                }
                e.Item=row;
            };
            view.VirtualMode=true;
        }

        public int Show(ScanReport report,string key,bool only)
        {
            bool reuse=source==report;
            if(reuse && query==key && only==filtered) return view.VirtualListSize;
            if(!reuse) { var rows=ordered(report); all=rows as List<T> ?? rows.ToList(); }
            var next=all;
            if(only || key.Length!=0) {
                next=new List<T>();
                bool narrow=reuse && (!filtered || only) && key.StartsWith(query,StringComparison.OrdinalIgnoreCase);
                foreach(var entry in narrow ? visible : all) {
                    if(only && !forReview(entry)) continue;
                    if(key.Length>0 && !contains(entry,key)) continue;
                    next.Add(entry);
                }
            }
            source=report; query=key; filtered=only;
            Bind(next);
            return next.Count;
        }

        private void Bind(List<T> next)
        {
            view.BeginUpdate();
            try {
                view.SelectedIndices.Clear();
                view.VirtualListSize=0;
                cache.Clear();
                visible=next;
                if(next!=null) view.VirtualListSize=next.Count;
            }
            finally { view.EndUpdate(); }
        }
        public void DropRows() { cache.Clear(); view.Invalidate(); }
        public void Clear()
        {
            Bind(null);
            all=null; source=null; query=null;
        }
    }

    internal sealed partial class ScanReport
    {
        private List<ModEntry> modOrder;
        internal List<ModEntry> OrderedMods() {
            if(modOrder==null) modOrder=Mods.OrderByDescending(x=>x.Level)
                .ThenBy(x=>x.FileName,StringComparer.OrdinalIgnoreCase).ToList();
            return modOrder;
        }
    }

    internal sealed partial class MainForm
    {
        private ReportTable<Finding> _findings;
        private ReportTable<DiskHitEntry> _diskHits;
        private ReportTable<BrowserHitEntry> _browser;
        private ReportTable<LoadedDllEntry> _dlls;
        private ReportTable<ModEntry> _mods;
        private readonly Timer _searchDelay=new Timer { Interval=95 };

        private static bool Has(string text,string key)
        {
            return text!=null && text.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0;
        }
        private void InitializeTables()
        {
            _searchDelay.Tick+=(s,e)=>RefreshActiveTableFilter();
            Disposed+=(s,e)=>_searchDelay.Dispose();
            _findings=new ReportTable<Finding>(_lvFindings,
                r=>r.Findings.OrderBy(x=>Review.Group(x)==Review.Context ? 1 : 0).ThenByDescending(x=>x.Level),
                f=>{ string g=Review.Group(f); return g!=Review.Context && g!=Review.Limit; },
                (f,key)=>key.IndexOf(' ')>=0 ? Has(Review.Group(f)+" "+f.Category+" "+f.Title+" "+f.Details,key) : Has(Review.Group(f),key) || Has(f.Category,key) || Has(f.Title,key) || Has(f.Details,key),
                f=>{
                    string g=Review.Group(f);
                    return new ListViewItem(new[]{T(g==Review.Context ? "Контекст" : g==Review.Limit ? "Нет данных" : "Подозрительно"),
                        T(g==Review.Context ? f.Category : g),Review.Heading(f),f.Details ?? ""}) {
                        Tag=f.TargetPath, ForeColor=g==Review.Context ? TextSecondary : g==Review.Limit ? AccentCyan : AccentAmber };
                });
            _diskHits=new ReportTable<DiskHitEntry>(_lvDiskHits,
                r=>r.DiskHits.OrderByDescending(x=>x.Level),h=>h.Level!=Severity.Info,
                (h,key)=>key.IndexOf(' ')>=0 ? Has(h.Type+" "+h.Name+" "+h.MatchedKeyword+" "+h.Path,key) : Has(h.Type,key) || Has(h.Name,key) || Has(h.MatchedKeyword,key) || Has(h.Path,key),
                h=>new ListViewItem(new[]{h.Type,h.Name,h.MatchedKeyword,h.LastModified,h.Path}) {
                    Tag=h.Path,ForeColor=h.Level==Severity.Critical ? AlertText : AccentAmber });
            _browser=new ReportTable<BrowserHitEntry>(_lvBrowser,
                r=>r.BrowserHits,b=>true,(b,key)=>key.IndexOf(' ')>=0 ? Has(b.Browser+" "+b.Keyword+" "+b.Url,key) : Has(b.Browser,key) || Has(b.Keyword,key) || Has(b.Url,key),
                b=>new ListViewItem(new[]{b.Browser,b.Keyword,b.Url}) { ForeColor=AccentCyan });
            _dlls=new ReportTable<LoadedDllEntry>(_lvDlls,
                r=>r.LoadedDlls.OrderByDescending(x=>x.Level).ThenBy(x=>x.Signed),d=>d.Level!=Severity.Info,
                (d,key)=>key.IndexOf(' ')>=0 ? Has(d.Status+" "+d.Name+" "+d.Path,key) : Has(d.Status,key) || Has(d.Name,key) || Has(d.Path,key),
                d=>new ListViewItem(new[]{d.Status,d.Pid==0 ? "—" : d.Pid.ToString(),T(d.Signed ? "Да" : "НЕТ"),d.Name,d.Path}) {
                    Tag=d.Path, ForeColor=d.Level==Severity.Critical ? AlertText : d.Level==Severity.Suspicious ? AccentAmber :
                        d.Pid==0 && (d.Status ?? "").StartsWith("ИНФО") ? TextSecondary : AccentGreen });
            _mods=new ReportTable<ModEntry>(_lvMods,
                r=>r.OrderedMods(),
                m=>m.Level!=Severity.Info,(m,key)=>key.IndexOf(' ')>=0 ? Has(m.FileName+" "+m.Match+" "+m.Evidence+" "+m.ModId+" "+m.FullPath,key) : Has(m.FileName,key) || Has(m.Match,key) || Has(m.Evidence,key) || Has(m.ModId,key) || Has(m.FullPath,key),
                m=>new ListViewItem(new[]{T(m.Status),m.FileName,m.Match ?? "",m.ModId ?? "",m.FullPath}) {
                    Tag=m.FullPath, ForeColor=m.Level==Severity.Suspicious ? AccentAmber : m.Status=="ПРАВИЛА" ? AccentCyan : TextSecondary });
        }
        private void ClearTables()
        {
            _searchDelay.Stop();
            _findings.Clear(); _diskHits.Clear(); _browser.Clear(); _dlls.Clear(); _mods.Clear();
        }
    }
}
