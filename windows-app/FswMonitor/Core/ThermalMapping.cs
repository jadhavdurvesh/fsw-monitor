using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FswMonitor.Core;

/// <summary>
/// Reconstructs an estimated 2D surface-temperature field from the six recorded thermocouples.
/// Sensor coordinates are configurable per session; defaults are a documented cross layout.
/// </summary>
public static class ThermalMapping
{
    public sealed class SensorPoint
    {
        public string Id { get; set; } = "";
        public double Xmm { get; set; }
        public double Ymm { get; set; }
        public string Channel { get; set; } = "";
    }

    public sealed class Layout
    {
        public int FormatVersion { get; set; } = 1;
        public double PlateLengthMm { get; set; } = 300;
        public double PlateWidthMm { get; set; } = 200;
        public int Columns { get; set; } = 61;
        public int Rows { get; set; } = 41;
        public double Power { get; set; } = 2;
        public List<SensorPoint> Sensors { get; set; } = new()
        {
            new() { Id = "T1", Channel = "temperature1_C", Xmm = 150, Ymm = 175 },
            new() { Id = "T2", Channel = "temperature2_C", Xmm = 275, Ymm = 100 },
            new() { Id = "T3", Channel = "temperature3_C", Xmm = 150, Ymm = 25 },
            new() { Id = "T4", Channel = "temperature4_C", Xmm = 25, Ymm = 100 },
            new() { Id = "T5", Channel = "temperature5_C", Xmm = 150, Ymm = 100 },
            new() { Id = "T6", Channel = "temperature6_C", Xmm = 150, Ymm = 150 }
        };
    }

    public sealed class Frame
    {
        public double ElapsedSeconds { get; set; }
        public DateTime Timestamp { get; set; }
        public double?[] SensorValuesC { get; set; } = Array.Empty<double?>();
        public double?[] GridC { get; set; } = Array.Empty<double?>();
        public int Rows { get; set; }
        public int Columns { get; set; }
    }

    public static Layout DefaultLayout() => new() { FormatVersion = 2 };

    public static Layout LoadLayout()
    {
        var layout = Storage.LoadJson<Layout>("thermal-layout.json");
        if (layout.Sensors == null || layout.Sensors.Count == 0) layout = DefaultLayout();
        layout.PlateLengthMm = Math.Max(1, layout.PlateLengthMm);
        layout.PlateWidthMm = Math.Max(1, layout.PlateWidthMm);

        // Migrate saved v1 top-left coordinates to v2 bottom-left coordinates once.
        if (layout.FormatVersion < 2)
        {
            foreach (var sensor in layout.Sensors)
                sensor.Ymm = layout.PlateWidthMm - sensor.Ymm;
            layout.FormatVersion = 2;
        }

        if (!layout.Sensors.Any(p => p.Id.Equals("T6", StringComparison.OrdinalIgnoreCase)))
        {
            var t6 = DefaultLayout().Sensors.First(p => p.Id == "T6");
            t6.Xmm = layout.PlateLengthMm * 0.5;
            t6.Ymm = layout.PlateWidthMm * 0.75;
            layout.Sensors.Add(t6);
        }
        SaveLayout(layout);
        return layout;
    }

    public static void SaveLayout(Layout layout) => Storage.SaveJson("thermal-layout.json", layout);

    public static Frame BuildFrame(Sample sample, Layout layout)
    {
        int rows = Math.Clamp(layout.Rows, 3, 201);
        int cols = Math.Clamp(layout.Columns, 3, 201);
        var points = layout.Sensors.Select(p => (Point: p, Value: Read(sample, p.Channel)))
            .Where(x => double.IsFinite(x.Value)).ToArray();
        var grid = new double?[rows * cols];

        for (int y = 0; y < rows; y++)
        for (int x = 0; x < cols; x++)
        {
            double px = cols <= 1 ? 0 : x * layout.PlateLengthMm / (cols - 1);
            double py = rows <= 1 ? 0 : layout.PlateWidthMm - y * layout.PlateWidthMm / (rows - 1);
            double weighted = 0, weights = 0;
            foreach (var item in points)
            {
                double dx = px - item.Point.Xmm, dy = py - item.Point.Ymm;
                double d2 = dx * dx + dy * dy;
                if (d2 < 1e-12) { weighted = item.Value; weights = 1; break; }
                double w = 1.0 / Math.Pow(Math.Sqrt(d2), Math.Clamp(layout.Power, 1, 4));
                weighted += item.Value * w;
                weights += w;
            }
            if (weights > 0) grid[y * cols + x] = weighted / weights;
        }

        return new Frame
        {
            ElapsedSeconds = sample.T, Timestamp = sample.Time,
            SensorValuesC = layout.Sensors.Select(p =>
            {
                double value = Read(sample, p.Channel);
                return double.IsFinite(value) ? (double?)value : null;
            }).ToArray(),
            GridC = grid, Rows = rows, Columns = cols
        };
    }

    static double Read(Sample s, string channel) => channel.ToLowerInvariant() switch
    {
        "temperature1_c" => s.T1, "temperature2_c" => s.T2, "temperature3_c" => s.T3,
        "temperature4_c" => s.T4, "temperature5_c" => s.T5, "temperature6_c" => s.T6,
        _ => s.Channels.TryGetValue(channel, out var v) ? v : double.NaN
    };
}

public static class ThermalExport
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void WriteArtifacts(string csvPath, IReadOnlyList<Sample> samples)
    {
        if (samples.Count == 0) return;
        var dir = Path.Combine(Path.GetDirectoryName(csvPath)!, Path.GetFileNameWithoutExtension(csvPath) + "_thermal");
        Directory.CreateDirectory(dir);
        var layout = ThermalMapping.LoadLayout();
        var frames = samples.Select(s => ThermalMapping.BuildFrame(s, layout)).ToList();

        File.WriteAllText(Path.Combine(dir, "layout.json"), JsonSerializer.Serialize(layout, JsonOptions), new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(dir, "frames.json"), JsonSerializer.Serialize(frames, JsonOptions), new UTF8Encoding(true));
        WriteGridCsv(Path.Combine(dir, "thermal_grid.csv"), frames, layout);
        File.WriteAllText(Path.Combine(dir, "playback.html"), BuildPlayback(frames, layout), new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(dir, "README.txt"),
            "Thermal data is interpolated from the six recorded surface thermocouples.\r\n" +
            "The default sensor coordinates are an example cross layout; edit layout.json to match the physical installation and regenerate from the source session CSV.\r\n" +
            "Interpolated cells are estimates, not direct measurements. Missing sensor readings remain unavailable.\r\n" +
            "frames.json stores every time frame; thermal_grid.csv stores the flattened grid per timestamp.\r\n" +
            "playback.html provides offline playback in a browser.\r\n", new UTF8Encoding(true));
    }

    static void WriteGridCsv(string path, IReadOnlyList<ThermalMapping.Frame> frames, ThermalMapping.Layout layout)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(true));
        w.WriteLine("timestamp,elapsed_s,row,column,x_mm,y_mm,temperature_C");
        foreach (var f in frames)
        for (int y = 0; y < f.Rows; y++)
        for (int x = 0; x < f.Columns; x++)
        {
            double? value = f.GridC[y * f.Columns + x];
            string F(double v) => double.IsFinite(v) ? v.ToString("R", Inv) : "";
            string FV(double? v) => v.HasValue ? F(v.Value) : "";
            w.WriteLine($"{f.Timestamp.ToString("o", Inv)},{F(f.ElapsedSeconds)},{y},{x},{F(x * layout.PlateLengthMm / (f.Columns - 1))},{F(layout.PlateWidthMm - y * layout.PlateWidthMm / (f.Rows - 1))},{FV(value)}");
        }
    }

    static string BuildPlayback(IReadOnlyList<ThermalMapping.Frame> frames, ThermalMapping.Layout layout)
    {
        var payload = JsonSerializer.Serialize(new { layout.PlateLengthMm, layout.PlateWidthMm, frames });
        string safe = payload.Replace("</", "<\\/");
        return """
<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>FSW Monitor Thermal Playback</title><style>
body{margin:0;background:#10151d;color:#e8edf5;font:14px Segoe UI,Arial;padding:24px}
main{max-width:1100px;margin:auto}.panel{background:#1a2330;border:1px solid #344255;border-radius:12px;padding:16px}
canvas{width:100%;height:auto;display:block;background:#111;border-radius:8px}
.controls{display:flex;gap:12px;align-items:center;flex-wrap:wrap;margin-top:14px}
button,select{background:#26364a;color:#fff;border:1px solid #52657d;border-radius:7px;padding:8px 12px}
input{flex:1;min-width:180px}small{color:#aebbd0}.legend{height:12px;border-radius:6px;background:linear-gradient(90deg,#183cba,#08a9c4,#28b45a,#f2d53c,#ed652b,#c71926);margin:12px 0 4px}
</style></head><body><main><h1>Thermal surface playback</h1><p>Interpolated surface-temperature estimate from recorded thermocouples.</p>
<section class="panel"><canvas id="map" width="915" height="615"></canvas><div class="legend"></div><small>Cool → hot · Fixed colour scale across the entire session</small>
<div class="controls"><button id="play">▶ Play</button><button id="step">Step</button><input id="seek" type="range" min="0" value="0"><select id="speed"><option value=".5">0.5×</option><option value="1" selected>1×</option><option value="2">2×</option><option value="5">5×</option><option value="10">10×</option></select></div>
<p id="info"></p><small>Blue circles mark thermocouple measurement positions. The coloured field between them is interpolated, not directly measured.</small></section></main>
<script>
const data = __PAYLOAD__;
const canvas=document.getElementById('map'),ctx=canvas.getContext('2d'),seek=document.getElementById('seek'),info=document.getElementById('info');
const frames=data.frames;seek.max=Math.max(0,frames.length-1);
const vals=frames.flatMap(f=>f.sensorValuesC.filter(Number.isFinite));
const lo=vals.length?Math.min(...vals):0,hi=vals.length?Math.max(...vals):1;
const palette=[[24,60,186],[8,169,196],[40,180,90],[242,213,60],[237,101,43],[199,25,38]];
function color(v){let t=hi === lo ? 0.5 : (v-lo)/(hi-lo);t=Math.max(0,Math.min(1,t));let z=t*(palette.length-1),i=Math.min(palette.length-2,Math.floor(z)),a=z-i;return palette[i].map((n,k)=>Math.round(n+(palette[i+1][k]-n)*a));}
function render(n){const f=frames[n];if(!f)return;const cellW=canvas.width/f.columns,cellH=canvas.height/f.rows;for(let y=0;y<f.rows;y++)for(let x=0;x<f.columns;x++){const v=f.gridC[y*f.columns+x];if(Number.isFinite(v)){const c=color(v);ctx.fillStyle='rgb('+c.join(',')+')';ctx.fillRect(x*cellW,y*cellH,Math.ceil(cellW),Math.ceil(cellH));}else{ctx.fillStyle='#30343a';ctx.fillRect(x*cellW,y*cellH,Math.ceil(cellW),Math.ceil(cellH));}}
ctx.strokeStyle='rgba(255,255,255,.8)';ctx.lineWidth=2;data.frames[n].sensorValuesC.forEach((v,i)=>{const s=layoutSensors[i];if(!s)return;const x=s.xMm/data.plateLengthMm*canvas.width,y=(1-s.yMm/data.plateWidthMm)*canvas.height;ctx.beginPath();ctx.arc(x,y,7,0,Math.PI*2);ctx.fillStyle='#0b1825';ctx.fill();ctx.stroke();ctx.fillStyle='white';ctx.font='bold 14px Segoe UI';ctx.fillText(s.id,x+10,y-8);});
seek.value=n;info.textContent='Frame '+(n+1)+' / '+frames.length+' · '+f.elapsedSeconds.toFixed(2)+' s · '+new Date(f.timestamp).toLocaleString();}
const layoutSensors=__SENSORS__;
let index=0,timer=null;function tick(){index=(index+1)%frames.length;render(index);}
function start(){if(timer)return;document.getElementById('play').textContent='Ⅱ Pause';const interval=Math.max(30,1000/Number(document.getElementById('speed').value));timer=setInterval(tick,interval);}
function stop(){clearInterval(timer);timer=null;document.getElementById('play').textContent='▶ Play';}
document.getElementById('play').onclick=()=>timer?stop():start();document.getElementById('step').onclick=()=>{stop();index=(index+1)%frames.length;render(index);};seek.oninput=()=>{stop();index=Number(seek.value);render(index);};document.getElementById('speed').onchange=()=>{if(timer){stop();start();}};
render(0);
</script></body></html>
""".Replace("__PAYLOAD__", safe).Replace("__SENSORS__", JsonSerializer.Serialize(layout.Sensors.Select(s => new { id = s.Id, xMm = s.Xmm, yMm = s.Ymm })));
    }
}
