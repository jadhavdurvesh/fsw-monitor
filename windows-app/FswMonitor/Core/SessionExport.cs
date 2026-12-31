using System.Globalization;
using System.Net;
using System.Text;
using System.IO.Compression;

namespace FswMonitor.Core;

public static class SessionExport
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double v) => double.IsFinite(v) ? v.ToString("0.###", Inv) : "—";
    static string E(string s) => WebUtility.HtmlEncode(s);

    public static string Svg(string title, IReadOnlyList<Sample> data, IReadOnlyList<(string Name, Func<Sample,double> Get)> series)
    {
        const double w=1100,h=440,l=76,r=24,t=48,b=48;
        var values=series.SelectMany(q=>data.Select(q.Get)).Where(double.IsFinite).ToArray();
        if(values.Length==0) values=new[]{0d,1d};
        double lo=values.Min(),hi=values.Max(); if(hi-lo<1e-9){lo-=1;hi+=1;} double pad=(hi-lo)*.08;lo-=pad;hi+=pad;
        double t0=data.Count>0?data[0].T:0,t1=data.Count>1?data[^1].T:t0+1;if(t1<=t0)t1=t0+1;
        double X(double x) => l + (x - t0) / (t1 - t0) * (w - l - r);
        double Y(double y) => t + (hi - y) / (hi - lo) * (h - t - b);
        string[] colors={"#ea580c","#db2777","#0d9488","#16a34a","#ca8a04","#2563eb","#7c3aed","#0891b2"};
        var s=new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\"><rect width=\"100%\" height=\"100%\" fill=\"white\"/><text x=\"{l}\" y=\"28\" font-family=\"Arial\" font-size=\"21\" font-weight=\"bold\">{E(title)}</text>");
        for(int i=0;i<=5;i++){double v=lo+(hi-lo)*i/5,y=Y(v);s.Append($"<path d=\"M{l} {y.ToString("0.##",Inv)} H{w-r}\" stroke=\"#e2e8f0\"/><text x=\"{l-10}\" y=\"{(y+4).ToString("0.##",Inv)}\" text-anchor=\"end\" font-family=\"Arial\" font-size=\"12\" fill=\"#475569\">{F(v)}</text>");}
        for(int j=0;j<series.Count;j++){var q=series[j];var path=new StringBuilder();bool open=false;foreach(var sm in data){double v=q.Get(sm);if(!double.IsFinite(v)){open=false;continue;}path.Append(open?" L ":" M ").Append(X(sm.T).ToString("0.##",Inv)).Append(' ').Append(Y(v).ToString("0.##",Inv));open=true;}if(path.Length>0)s.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{colors[j%colors.Length]}\" stroke-width=\"2.4\"/>");s.Append($"<text x=\"{l+j%4*250}\" y=\"{h-10-j/4*16}\" font-family=\"Arial\" font-size=\"12\" fill=\"{colors[j%colors.Length]}\">● {E(q.Name)}</text>");}
        s.Append($"<text x=\"{w/2}\" y=\"{h-1}\" text-anchor=\"middle\" font-family=\"Arial\" font-size=\"12\">Elapsed time (s)</text></svg>");return s.ToString();
    }

    static List<(string Name,Func<Sample,double> Get)> BuiltIn(string group, IReadOnlyList<Sample> data)
    {
        var all=new List<(string,Func<Sample,double>)>();
        if(group=="Temperature"){all.Add(("T1",s=>s.T1));all.Add(("T2",s=>s.T2));all.Add(("T3",s=>s.T3));all.Add(("T4",s=>s.T4));all.Add(("T5",s=>s.T5));}
        else if(group=="Temperature change"){all.Add(("ΔT1",s=>s.DT1));all.Add(("ΔT2",s=>s.DT2));all.Add(("ΔT3",s=>s.DT3));all.Add(("ΔT4",s=>s.DT4));all.Add(("ΔT5",s=>s.DT5));}
        else if(group=="Force and vibration"){all.Add(("Force",s=>s.Force));all.Add(("Vibration",s=>s.Vib));}
        else if(group=="Acceleration"){all.Add(("X",s=>s.X));all.Add(("Y",s=>s.Y));all.Add(("Z",s=>s.Z));}
        if(group=="Additional channels")
        {
            var known=new HashSet<string>(new[]{"temperature1_C","temperature2_C","temperature3_C","temperature4_C","temperature5_C","temp1_change_C","temp2_change_C","temp3_change_C","temp4_change_C","temp5_change_C","force_N","x_ms2","y_ms2","z_ms2","vibration_resultant_ms2","raw_temperature1_C","raw_temperature2_C","raw_force_N"},StringComparer.OrdinalIgnoreCase);
            foreach(var key in data.SelectMany(x=>x.Channels.Keys).Where(k=>!known.Contains(k)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))
                all.Add((key,s=>s.Channels.TryGetValue(key,out var v)?v:double.NaN));
        }
        return all;
    }

    public static string BuildReport(string csvPath, IReadOnlyList<Sample> data, SessionMetadata meta)
    {
        var b=new StringBuilder("<!doctype html><html><head><meta charset=\"utf-8\"><title>FSW Experiment Report</title><style>body{font:14px Segoe UI,Arial;max-width:1100px;margin:36px auto;padding:0 22px;color:#172033}table{border-collapse:collapse;width:100%;margin:16px 0}td,th{border:1px solid #dbe2ea;padding:8px;text-align:left}th{background:#f1f5f9}.grid{display:grid;grid-template-columns:repeat(3,1fr);gap:10px}.tile{background:#f8fafc;border:1px solid #e2e8f0;padding:12px}svg{max-width:100%;height:auto;margin:12px 0}</style></head><body><h1>FSW Monitor — Experiment Report</h1><div class=\"grid\">");
        void Tile(string k,string v)=>b.Append($"<div class=\"tile\"><b>{E(k)}</b><br>{E(v)}</div>");
        Tile("Start",(meta.StartedLocal==default?(data.FirstOrDefault()?.Time??DateTime.MinValue):meta.StartedLocal).ToString("O"));Tile("End",(meta.EndedLocal==default?(data.LastOrDefault()?.Time??DateTime.MinValue):meta.EndedLocal).ToString("O"));Tile("Duration",TimeSpan.FromSeconds(Math.Max(0,meta.DurationSeconds>0?meta.DurationSeconds:(data.Count>1?data[^1].T-data[0].T:0))).ToString(@"d\.hh\:mm\:ss"));Tile("Samples",data.Count.ToString(Inv));Tile("Transport",meta.Transport);Tile("Lost packets",meta.LostPackets.ToString(Inv));
        b.Append("</div><h2>Channel statistics</h2><table><tr><th>Channel</th><th>Valid samples</th><th>Minimum</th><th>Maximum</th><th>Average</th><th>Std dev</th></tr>");
        foreach(var q in new[]{"Temperature","Temperature change","Force and vibration","Acceleration","Additional channels"})foreach(var x in BuiltIn(q,data)){var st=Analysis.Compute(data,0,x.Get);if(st.N>0)b.Append($"<tr><td>{E(x.Name)}</td><td>{st.N}</td><td>{F(st.Min)}</td><td>{F(st.Max)}</td><td>{F(st.Mean)}</td><td>{F(st.Std)}</td></tr>");}
        b.Append("</table><h2>Graphs</h2>");
        foreach(var q in new[]{"Temperature","Temperature change","Force and vibration","Acceleration"}){var series=BuiltIn(q,data);if(series.Count>0)b.Append(Svg(q,data,series));}
        b.Append($"<p>Raw data: {E(Path.GetFileName(csvPath))}. Invalid readings are blank and excluded from statistics.</p></body></html>");return b.ToString();
    }

    public static void WriteArtifacts(string csvPath,IReadOnlyList<Sample> data,SessionMetadata meta)
    {
        string root=Path.ChangeExtension(csvPath,null);
        File.WriteAllText(root+"_report.html",BuildReport(csvPath,data,meta),new UTF8Encoding(true));
        var zipPath=root+"_graphs.zip"; if(File.Exists(zipPath))File.Delete(zipPath);
        using var zip=ZipFile.Open(zipPath,ZipArchiveMode.Create);
        foreach(var group in new[]{"Temperature","Temperature change","Force and vibration","Acceleration"})
        {var series=BuiltIn(group,data);if(series.Count==0)continue;var entry=zip.CreateEntry(group.ToLowerInvariant().Replace(' ','_')+".svg");using var w=new StreamWriter(entry.Open(),new UTF8Encoding(false));w.Write(Svg(group,data,series));}
    }
}
