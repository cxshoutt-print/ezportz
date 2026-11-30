// Telemetry is read-only. Values are nullable and retain their source/freshness.
// Native FPS is the runtime window caption (rounded); FG rate uses real interval
// counts returned by Streamline, not an assumed multiplier or scanout measurement.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PortWatchWorkbench {
public sealed class TelemetryReader : IDisposable {
    readonly Dictionary<string,long> offsets = new Dictionary<string,long>();
    readonly Dictionary<string,string> pending = new Dictionary<string,string>();
    readonly Queue<double> medians = new Queue<double>();
    readonly Queue<Dictionary<string,object>> logs = new Queue<Dictionary<string,object>>();
    static readonly Regex ansi = new Regex("\x1b\\[[0-9;]*m");
    static readonly CultureInfo ci = CultureInfo.InvariantCulture;
    DateTime? frameUtc, nativeUtc, vendorUtc, previousFgUtc;
    double? native, vendor, p99, draws;
    string fg = "Waiting for runtime";
    long allFrames, allShown;
    bool frameGenRequested;
    public TelemetryReader(bool frameGen) { frameGenRequested = frameGen; if(!frameGen) fg="Off by profile"; }
    static double D(string v) { return Double.Parse(v, ci); }
    static object Value(double? v) { return v.HasValue ? (object)v.Value : null; }
    public void Read(string path) {
        if(!File.Exists(path)) return;
        long offset; if(!offsets.TryGetValue(path,out offset)) offset=0;
        string part; if(!pending.TryGetValue(path,out part)) part="";
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            if(f.Length<offset) { offset=0;part=""; }
            f.Position=offset;
            int count=(int)Math.Min(262144, f.Length-offset);
            byte[] bytes=new byte[count]; int read=f.Read(bytes,0,count);
            offsets[path]=offset+read;
            string text=part+Encoding.UTF8.GetString(bytes,0,read);
            int end=text.LastIndexOf('\n');
            if(end>=0) {
                foreach(string line in text.Substring(0,end).Split('\n')) AcceptLine(line.TrimEnd('\r'));
                part=text.Substring(end+1);
            } else part=text;
            pending[path]=part.Length>65536 ? part.Substring(part.Length-65536) : part;
        }
    }
    public void AcceptLine(string raw) {
        string line=ansi.Replace(raw,"");
        if(line.Length==0) return;
        DateTime stamp=DateTime.UtcNow;
        Match time=Regex.Match(line,@"^\s*(\d{4}-\d\d-\d\dT[0-9:.]+Z)");
        if(time.Success) DateTime.TryParse(time.Groups[1].Value,ci,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out stamp);
        Match m=Regex.Match(line,@"frame times:\s+(\d+) frames, median ([\d.]+) ms, p95 ([\d.]+), p99 ([\d.]+)");
        if(m.Success) {
            allFrames+=Int64.Parse(m.Groups[1].Value,ci);
            medians.Enqueue(D(m.Groups[2].Value));while(medians.Count>120)medians.Dequeue();
            p99=D(m.Groups[4].Value); frameUtc=stamp;
        }
        m=Regex.Match(line,@"(?<![\w.])([\d.]+) fps,\s+([\d.]+) ms/frame.*?([\d.]+) draws/frame");
        if(m.Success) { native=D(m.Groups[1].Value);draws=D(m.Groups[3].Value);nativeUtc=stamp; }
        m=Regex.Match(line,@"DLSS Frame Generation:\s+(\d+) presents with it on,\s+(\d+) off,\s+(\d+) frames shown by it \(status (0x[0-9a-fA-F]+),\s+(\d+) generated");
        if(m.Success) {
            long on=Int64.Parse(m.Groups[1].Value,ci), off=Int64.Parse(m.Groups[2].Value,ci), shown=Int64.Parse(m.Groups[3].Value,ci);
            bool healthy=m.Groups[4].Value=="0x0" && line.IndexOf("not running",StringComparison.OrdinalIgnoreCase)<0;
            allShown+=shown; vendor=null;
            if(previousFgUtc.HasValue && healthy && on>0 && shown>0) {
                double seconds=(stamp-previousFgUtc.Value).TotalSeconds;
                if(seconds>0 && seconds<30) vendor=shown/seconds;
            }
            fg=healthy && on>0 && shown>0 ? (off==0 ? "Vendor frames reported" : "Vendor frames reported on some presents") :
                (healthy ? (on>0 ? "Requested · awaiting vendor frames" : "Waiting for eligible frames") : "Unavailable · "+m.Groups[4].Value);
            previousFgUtc=stamp;vendorUtc=stamp;
        } else if(line.IndexOf("frame generation stays off",StringComparison.OrdinalIgnoreCase)>=0 ||
                  line.IndexOf("Frame Generation: a present failed",StringComparison.OrdinalIgnoreCase)>=0) {
            fg="Runtime reported unavailable";vendor=null;vendorUtc=stamp;
        }
        string level=line.IndexOf("ERROR",StringComparison.Ordinal)>=0 ? "error" :
            line.IndexOf("WARN",StringComparison.Ordinal)>=0 ? "warn" : "info";
        string message=line;
        if(time.Success) message=line.Substring(time.Length).Trim();
        if(message.Length>650) message=message.Substring(0,650);
        logs.Enqueue(new Dictionary<string,object>{{"utc",stamp.ToString("o")},{"level",level},{"message",message}});
        while(logs.Count>60)logs.Dequeue();
    }
    public void ReadCaption(string caption) {
        // A frozen window caption is never used as a fresh heartbeat.
        if(!frameUtc.HasValue || (DateTime.UtcNow-frameUtc.Value).TotalSeconds>5)return;
        Match m=Regex.Match(caption??"", @"VIctory\s+([\d.]+) fps\s+([\d.]+) ms/frame\s+([\d.]+) draws/frame");
        if(m.Success) {native=D(m.Groups[1].Value);draws=D(m.Groups[3].Value);nativeUtc=frameUtc;}
    }
    public Dictionary<string,object> Snapshot() {
        DateTime now=DateTime.UtcNow;
        bool nf=nativeUtc.HasValue && (now-nativeUtc.Value).TotalSeconds<=5;
        bool vf=vendorUtc.HasValue && (now-vendorUtc.Value).TotalSeconds<=5;
        bool ff=frameUtc.HasValue && (now-frameUtc.Value).TotalSeconds<=5;
        return new Dictionary<string,object> {
            {"nativeFps",nf?Value(native):null},{"vendorShownFps",vf?Value(vendor):null},
            {"onePercentLowFps",null},{"p99FrameMs",ff?Value(p99):null},
            {"frameTimesMs",medians.ToArray()},{"fgStatus",frameGenRequested&&!vf&&vendorUtc.HasValue?"Telemetry stale":fg},
            {"nativeFpsSource","Runtime caption (rounded), or runtime log"},
            {"vendorFpsSource","Streamline interval count / elapsed time; not independent scanout"},
            {"frameGraphSource","Runtime per-interval medians, approximately 1 second"},
            {"nativeSampleUtc",nativeUtc.HasValue?(object)nativeUtc.Value.ToString("o"):null},
            {"vendorSampleUtc",vendorUtc.HasValue?(object)vendorUtc.Value.ToString("o"):null},
            {"drawsPerFrame",ff?Value(draws):null},{"logEntries",logs.ToArray()},
            {"totalPresentIntervals",allFrames},{"totalVendorShown",allShown}
        };
    }
    public void Dispose() { }
}
public sealed class WorkbenchSensors : IDisposable {
    readonly List<PerformanceCounter> logical = new List<PerformanceCounter>();
    PerformanceCounter total, clock;
    readonly string gpuTool, cpuName;
    DateTime lastGpu=DateTime.MinValue;
    Process pendingProbe;
    string probeWarning;
    Dictionary<string,object> gpu=new Dictionary<string,object>();
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Auto)]
    class MemoryStatus {public uint length=(uint)Marshal.SizeOf(typeof(MemoryStatus));public uint load;public ulong total,available,pageTotal,pageAvailable,virtualTotal,virtualAvailable,extended;}
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GlobalMemoryStatusEx([In,Out] MemoryStatus memory);
    public WorkbenchSensors(string nvidiaSmiPath, string processorName) {
        gpuTool=nvidiaSmiPath;cpuName=processorName;
        try { total=new PerformanceCounter("Processor","% Processor Time","_Total",true);total.NextValue(); } catch{total=null;}
        try {
            foreach(string s in new PerformanceCounterCategory("Processor").GetInstanceNames().Where(s=>s!="_Total").OrderBy(s=>Int32.Parse(s,CultureInfo.InvariantCulture))) {
                var p=new PerformanceCounter("Processor","% Processor Time",s,true);p.NextValue();logical.Add(p);
            }
        } catch { foreach(var p in logical)p.Dispose();logical.Clear(); }
        try{clock=new PerformanceCounter("Processor Information","Processor Frequency","_Total",true);clock.NextValue();}catch{clock=null;}
    }
    static object Sample(PerformanceCounter p) {
        try {if(p==null)return null;double v=p.NextValue();return Double.IsNaN(v)||Double.IsInfinity(v)?null:(object)v;}catch{return null;}
    }
    static object Number(string s) {double d;return Double.TryParse(s.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out d)?(object)d:null;}
    void Gpu() {
        if(pendingProbe!=null && !DrainProbes()) { probeWarning="Owned GPU query is still draining; new queries paused"; return; }
        if((DateTime.UtcNow-lastGpu).TotalSeconds<2)return;
        lastGpu=DateTime.UtcNow; gpu.Clear();
        if(String.IsNullOrEmpty(gpuTool)||!File.Exists(gpuTool))return;
        var info=new ProcessStartInfo(gpuTool,"--query-gpu=name,utilization.gpu,temperature.gpu,power.draw,clocks.gr,memory.used,memory.total --format=csv,noheader,nounits");
        info.UseShellExecute=false;info.CreateNoWindow=true;info.RedirectStandardOutput=true;info.RedirectStandardError=true;
        Process p=null;
        try {
            p=Process.Start(info);
            if(!p.WaitForExit(1200)) {
                probeWarning="GPU sensor query timed out; terminating only that query";
                pendingProbe=p;p=null;DrainProbes();return;
            }
            if(p.ExitCode!=0){probeWarning="GPU sensor query failed";return;}
            string row=p.StandardOutput.ReadLine();
            if(row==null)return;
            string[] a=row.Split(',');if(a.Length!=7)return;
            gpu["gpuName"]=a[0].Trim();gpu["gpuLoadPercent"]=Number(a[1]);gpu["gpuTemperatureC"]=Number(a[2]);
            gpu["powerW"]=Number(a[3]);gpu["gpuClockMhz"]=Number(a[4]);gpu["vramUsedMiB"]=Number(a[5]);gpu["vramTotalMiB"]=Number(a[6]);
            probeWarning=null;
        }catch(Exception e){probeWarning=e.GetType().Name;if(p!=null){pendingProbe=p;p=null;}}
        finally{if(p!=null)p.Dispose();}
    }
    public Dictionary<string,object> Snapshot() {
        Gpu();
        var r=new Dictionary<string,object>{
            {"gpuName",null},{"cpuName",cpuName},{"gpuLoadPercent",null},{"gpuTemperatureC",null},{"gpuHotspotC",null},
            {"powerW",null},{"gpuClockMhz",null},{"vramUsedMiB",null},{"vramTotalMiB",null},
            {"cpuLoadPercent",Sample(total)},{"cpuTemperatureC",null},{"cpuClockMhz",Sample(clock)},
            {"ramUsedMiB",null},{"ramTotalMiB",null},{"drawsPerFrame",null},
            {"logicalCpuPercent",logical.Select(p=>Sample(p)).ToArray()},
            {"logicalCpuScope","All Windows processes, per logical processor"},{"sensorWarning",probeWarning}
        };
        foreach(var kv in gpu)r[kv.Key]=kv.Value;
        var mem=new MemoryStatus();
        if(GlobalMemoryStatusEx(mem)){r["ramUsedMiB"]=(mem.total-mem.available)/1048576.0;r["ramTotalMiB"]=mem.total/1048576.0;}
        return r;
    }
    public bool DrainProbes(){
        if(pendingProbe==null)return true;
        try{
            if(!pendingProbe.HasExited){try{pendingProbe.Kill();}catch{}}
            if(!pendingProbe.WaitForExit(250))return false;
            pendingProbe.Dispose();pendingProbe=null;return true;
        }catch{return false;}
    }
    public void Dispose(){
        if(!DrainProbes())throw new InvalidOperationException("Owned GPU query has not exited");
        if(total!=null)total.Dispose();if(clock!=null)clock.Dispose();foreach(var p in logical)p.Dispose();
    }
}
}
