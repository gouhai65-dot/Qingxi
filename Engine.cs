using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace QingXi
{
    internal sealed class Frame
    {
        internal Sample Sample;
        internal List<Group> Groups;
        internal HashSet<int> Audio;
    }

    internal sealed class Observer
    {
        private readonly Scanner scanner=new Scanner();
        private readonly Meter meter=new Meter();
        internal Frame Read()
        {
            Sample s=meter.Read();
            return new Frame { Sample=s, Groups=scanner.Scan(s.SystemTime), Audio=AudioGuard.ActivePids() };
        }
    }

    internal sealed class Record
    {
        internal double Since, LowerUntil, LimitUntil, LastTrim=-1000, LastTry=-1000;
        internal int Busy, Hot;
        internal string Reason="";
        internal bool Eligible;
    }

    // All decisions and changes are serialized on the dispatcher. Sampling runs on an MTA worker.
    internal sealed class Engine : IDisposable
    {
        private const long MB=1048576;
        private readonly List<Lease> leases=new List<Lease>();
        private readonly Dictionary<string,Record> states=new Dictionary<string,Record>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,double> cooldown=new Dictionary<string,double>();
        private readonly Dictionary<string,long> measure=new Dictionary<string,long>();
        private double lastBatch=-999;
        private int highRam;
        private long availableBefore;
        internal readonly HashSet<string> Excluded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> History=new List<string>();
        internal bool Enabled=true;
        internal string Summary="启动后自动监测，前台应用与活跃音频优先保护。";
        internal int Lowered { get { return leases.Select(l=>l.Target.Path).Distinct().Count(); } }
        internal bool Pending { get { return leases.Any(l=>l.Restoring); } }
        internal int TrimCount {get; private set;}
        internal static double Now { get { return (double)Stopwatch.GetTimestamp()/Stopwatch.Frequency; } }
        internal static string Size(long b) {
            return b<0?"—":b>=1024*MB?(b/(1024.0*MB)).ToString("0.00")+" GB":(b/(double)MB).ToString("0")+" MB";
        }
        internal void Log(string note)
        {
            Summary=note;
            History.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"    "+note);
            if(History.Count>80) History.RemoveAt(History.Count-1);
        }
        internal string Status(Group g)
        {
            Record s;
            if (Excluded.Contains(g.Path)) return "已排除";
            if (!Enabled) return "已暂停";
            if (!states.TryGetValue(g.Path,out s)) return "采样中";
            if (leases.Any(l=>l.Target.Path==g.Path && l.Restoring)) return "恢复重试";
            if (s.Reason!="") return s.Reason;
            Lease tight=leases.FirstOrDefault(l=>l.Target.Path==g.Path && l.Budget.Active);
            if(tight!=null) return "节流 · "+tight.Budget.Width+" 核";
            if(leases.Any(l=>l.Target.Path==g.Path)) return "CPU 降载中";
            if(Now-s.LastTrim<60) return "已整理内存";
            return "后台监测";
        }
        private void Release(Func<Lease,bool> predicate)
        {
            for(int i=leases.Count-1;i>=0;i--)
            {
                Lease l=leases[i];
                if(predicate(l) && l.Restore()) { l.Dispose(); leases.RemoveAt(i); }
            }
        }
        internal void Pause(bool pause)
        {
            Enabled=!pause; states.Clear(); highRam=0;
            if(pause) Release(l=>true);
            Log(!pause ? "自动调节已开启。" : Pending ? "已暂停，部分 CPU 设置正在重试恢复。" : "已暂停自动调节，已撤销 CPU 调整。");
        }
        internal void ToggleExclude(Group g)
        {
            if(Excluded.Add(g.Path))
            {
                Release(l=>l.Target.Path==g.Path); states.Remove(g.Path);
                Log("已排除 "+g.Name+"，本次运行不再调节它。");
            }
            else { Excluded.Remove(g.Path); states.Remove(g.Path); Log(g.Name+" 已重新加入监测。"); }
        }
        internal void Focus(int pid,List<Group> groups)
        {
            if(pid<=0) return;
            Group selected=groups.FirstOrDefault(g=>g.Members.Any(m=>m.Id==pid));
            string path=selected!=null ? selected.Path : "";
            if (path=="" && leases.Count>0)
                using(Handle h=Native.OpenProcess(Native.Query,false,pid)) path=Native.ImagePath(h);
            if(path=="") return;
            Record s;
            if(states.TryGetValue(path,out s)) { Reset(s,Now); s.Reason="前台保护"; }
            int count=leases.Count;
            Release(l=>String.Equals(l.Target.Path,path,StringComparison.OrdinalIgnoreCase));
            if(count!=leases.Count) Log(System.IO.Path.GetFileNameWithoutExtension(path)+" 已切回前台，已撤销 CPU 调整。");
        }
        private static void Reset(Record s,double time)
        {
            s.Since=time; s.LowerUntil=s.LimitUntil=0; s.Busy=s.Hot=0; s.Eligible=false;
        }
        private static bool InBackground(Group g)
        {
            int id=Native.Foreground();
            if(id<=0 || g.Members.Any(p=>p.Id==id)) return false;
            using(Handle h=Native.OpenProcess(Native.Query,false,id))
            {
                string p=Native.ImagePath(h);
                return p!="" && !String.Equals(p,g.Path,StringComparison.OrdinalIgnoreCase) && id==Native.Foreground();
            }
        }
        private string Blocked(Group g,Frame f,int fg)
        {
            if(!Enabled) return "已暂停";
            if(Excluded.Contains(g.Path)) return "已排除";
            if(fg<=0 || g.Members.Any(p=>p.Id==fg)) return "前台保护";
            if(f.Audio==null) return "音频状态未知";
            if(g.Members.Any(p=>f.Audio.Contains(p.Id))) return "音频保护";
            if(g.Transferring) return "读写繁忙";
            if(g.Cpu<0) return "采样中";
            return "";
        }
        internal void Step(Frame f,bool manual,double now)
        {
            Sample sample=f.Sample;
            int foreground=Native.Foreground();
            if(!Enabled) { Release(l=>true); return; }
            Measure(f);
            highRam=sample.MemoryPercent>=85?Math.Min(3,highRam+1):0;
            var alive=new HashSet<string>(f.Groups.Select(g=>g.Path),StringComparer.OrdinalIgnoreCase);
            foreach(string k in states.Keys.Where(p=>!alive.Contains(p)).ToList()) states.Remove(k);
            foreach(string k in cooldown.Keys.Where(p=>now-cooldown[p]>=300).ToList()) cooldown.Remove(k);
            var keep=new HashSet<string>();
            List<Group> cpuTargets=new List<Group>();
            List<Group> ramTargets=new List<Group>();
            foreach(Group g in f.Groups)
            {
                Record st;
                if(!states.TryGetValue(g.Path,out st)) states[g.Path]=st=new Record {Since=now};
                st.Reason=Blocked(g,f,foreground);
                if(st.Reason!="") { Reset(st,now); continue; }
                if(manual) st.Since=now-12;
                st.Busy=(g.Cpu>=5 || (sample.CpuPercent>=65 && g.Cpu>=1))?Math.Min(st.Busy+1,3):0;
                st.Hot=(g.Cpu>=15 && sample.CpuPercent>=75)?Math.Min(st.Hot+1,3):0;
                if(now-st.Since<12) { st.Reason="短时保护"; continue; }
                st.Eligible=true;
                if(st.Busy>=3 || manual) st.LowerUntil=now+(manual?120:30);
                if(st.Hot>=3 || (manual && g.Cpu>=15)) st.LimitUntil=now+30;
                if(now<st.LowerUntil)
                {
                    cpuTargets.Add(g);
                    foreach(Member p in g.Members) keep.Add(p.Key);
                }
                if(g.Cpu<3 && (manual || (highRam>=3 && now-lastBatch>=30))) ramTargets.Add(g);
            }
            int previous=leases.Count;
            Release(l=>l.Restoring || !keep.Contains(l.Target.Key));
            if(leases.Count<previous) Log("负载或应用状态已变化，已撤销相应 CPU 调整。");
            int newCpu=0;
            foreach(Group g in cpuTargets)
            {
                if(!InBackground(g)) continue;
                Record st=states[g.Path];
                bool retry=manual || now-st.LastTry>=10;
                if(retry) st.LastTry=now;
                foreach(Member m in g.Members)
                {
                    Lease l=leases.FirstOrDefault(x=>x.Target.Key==m.Key);
                    if(l==null && retry)
                    {
                        Handle h=m.Acquire(Native.Change);
                        if(h==null) continue;
                        uint cls=Native.GetPriorityClass(h);
                        if((cls!=Native.Normal && cls!=Native.Below && cls!=Native.Idle) || !InBackground(g)) { h.Dispose(); continue; }
                        l=new Lease(m,g.Path,h); leases.Add(l);
                        l.Lower();
                        if(now<st.LimitUntil) l.Limit(true);
                        if(!l.HasChange) { leases.Remove(l); l.Dispose(); continue; }
                        newCpu++;
                    }
                    else if(l!=null && !l.Restoring && InBackground(g)) l.Limit(now<st.LimitUntil);
                }
            }
            int trimmed=0;
            if(ramTargets.Count>0)
            {
                var targets=ramTargets.SelectMany(g=>g.Members.Where(p=>p.Cpu>=0 && p.Cpu<1 && p.Bytes>=(manual?32:64)*MB
                    && !cooldown.ContainsKey(p.Key)).Select(p=>new {App=g,Process=p})).OrderByDescending(x=>x.Process.Bytes);
                foreach(var t in targets)
                {
                    if(trimmed>=(manual?10:3)) break;
                    using(Handle h=t.Process.Acquire(Native.Quota))
                    {
                        if(h==null) continue;
                        uint cls=Native.GetPriorityClass(h);
                        if(cls!=Native.Normal && cls!=Native.Below && cls!=Native.Idle) continue;
                        long before=Native.WorkingSet(h);
                        if(before<32*MB || !InBackground(t.App) || !Native.K32EmptyWorkingSet(h)) continue;
                        measure[t.Process.Key]=before;
                        cooldown[t.Process.Key]=now; states[t.App.Path].LastTrim=now;
                        lastBatch=now; trimmed++; TrimCount++;
                    }
                }
            }
            if(trimmed>0)
            {
                availableBefore=sample.AvailableBytes;
                Log((manual?"手动":"自动")+"整理 "+trimmed+" 个后台进程，正在复测工作集。"+(newCpu>0?"  CPU 降载 "+newCpu+" 个进程。":""));
            }
            else if(newCpu>0) Log("已为 "+newCpu+" 个后台进程开启 CPU 降载，切回时自动恢复。");
            else if(manual) Log(f.Audio==null?"暂时无法确认音频会话，已跳过本次调节。":"没有需要新增调节的进程。前台、繁忙和近期整理过的进程会跳过。");
            if(Pending) Summary="有 CPU 设置尚未恢复，正在自动重试。";
        }
        private void Measure(Frame f)
        {
            if(measure.Count==0) return;
            var current=f.Groups.SelectMany(g=>g.Members).Where(p=>measure.ContainsKey(p.Key) && p.Bytes>=0).ToList();
            if(current.Count!=0)
                Log(current.Count+" 个进程工作集 "+Size(current.Sum(m=>measure[m.Key]))+" → "+Size(current.Sum(m=>m.Bytes))+
                    "    ·    整机可用 "+Size(availableBefore)+" → "+Size(f.Sample.AvailableBytes));
            else Log("已整理的进程已退出或不可读，已跳过复测。");
            measure.Clear();
        }
        public void Dispose() { Release(l=>true); foreach(Lease l in leases) l.Dispose(); leases.Clear(); }
    }
}
