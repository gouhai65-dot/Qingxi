using System;
using System.Collections.Generic;
using System.Linq;

namespace QingXi
{
    // Keyed by PID and creation time. Never reuse a cooldown for a new process.
    internal sealed class FollowUp
    {
        private sealed class Entry
        {
            internal long Before;
            internal double At, Until;
            internal bool Checked, Extended;
        }
        private sealed class Batch
        {
            internal long Available;
            internal double At;
            internal bool Early;
            internal readonly Dictionary<string,Entry> Items=new Dictionary<string,Entry>();
        }
        private readonly Dictionary<string,Entry> cooling=new Dictionary<string,Entry>();
        private readonly List<Batch> pending=new List<Batch>();
        internal bool Cooling(Member p) { return cooling.ContainsKey(p.Key); }
        internal bool Rebounded(Group g)
        {
            return g.Members.Any(p=>cooling.ContainsKey(p.Key) && cooling[p.Key].Extended);
        }
        internal bool Watching(Group g)
        {
            return g.Members.Any(p=>cooling.ContainsKey(p.Key) && !cooling[p.Key].Checked);
        }
        internal void Track(Member member,long before,long available,double now)
        {
            var batch=pending.LastOrDefault();
            if(batch==null || batch.At!=now)
            {
                batch=new Batch {At=now,Available=available};
                pending.Add(batch);
            }
            var item=new Entry {Before=before,At=now,Until=now+300};
            cooling[member.Key]=batch.Items[member.Key]=item;
        }
        internal void Cancel()
        {
            foreach(var batch in pending) foreach(var item in batch.Items.Values) item.Checked=true;
            pending.Clear();
        }
        internal void Observe(Frame f,double now,Action<string> log)
        {
            foreach(var key in cooling.Keys.Where(k=>now>=cooling[k].Until).ToList()) cooling.Remove(key);
            if(pending.Count==0) return;
            foreach(var batch in pending.ToArray())
            {
                double elapsed=now-batch.At;
                bool final=elapsed>=30;
                if(elapsed<1 || (!final && batch.Early)) continue;
                if(final)
                {
                    pending.Remove(batch);
                    foreach(var item in batch.Items.Values) item.Checked=true;
                }
                if(elapsed>60) continue;
                var current=f.Groups.SelectMany(g=>g.Members).Where(m=>m.Bytes>=0 && batch.Items.ContainsKey(m.Key)).ToList();
                if(!current.Any())
                {
                    log("已整理的进程已退出或不可读，跳过复测。");
                    pending.Remove(batch);
                    foreach(var item in batch.Items.Values) item.Checked=true;
                    continue;
                }
                batch.Early=true;
                int rebound=0;
                if(final) foreach(var member in current)
                {
                    Entry item=batch.Items[member.Key];
                    if(member.Bytes<item.Before*0.8) continue;
                    item.Extended=true;
                    item.Until=item.At+1800;
                    rebound++;
                }
                string detail=(final?Math.Round(elapsed)+" 秒复测":"首次复测")+"  ·  "+current.Count+" 个进程工作集 "+
                    Engine.Size(current.Sum(m=>batch.Items[m.Key].Before))+" → "+Engine.Size(current.Sum(m=>m.Bytes));
                if(rebound>0) detail+="  ·  "+rebound+" 个快速回升，冷却延长至 30 分钟";
                else detail+="  ·  整机可用 "+Engine.Size(batch.Available)+" → "+Engine.Size(f.Sample.AvailableBytes);
                log(detail);
            }
        }
    }
}
