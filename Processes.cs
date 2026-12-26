using System;
using System.Collections.Generic;
using System.Linq;

namespace QingXi
{
    internal sealed class Windows
    {
        internal readonly HashSet<int> Min = new HashSet<int>(), Open = new HashSet<int>();
        internal readonly bool Valid;
        internal Windows()
        {
            Valid = Native.EnumWindows(Inspect, IntPtr.Zero);
            int fg = Native.Foreground();
            if (fg > 0) Open.Add(fg);
        }
        private bool Inspect(IntPtr w, IntPtr arg)
        {
            int id;
            if (Native.IsWindowVisible(w) && (Native.GetWindowLongW(w, -20) & 0x80) == 0
                && Native.GetWindowTextLengthW(w) > 0 && Native.GetWindowThreadProcessId(w, out id) != 0)
            {
                if (Native.IsIconic(w)) Min.Add(id); else Open.Add(id);
            }
            return true;
        }

    }

    internal sealed class Member
    {
        internal int Id, Parent;
        internal long Created, Time, Bytes, Io;
        internal double Cpu = -1;
        internal string Path;
        internal string Key { get { return Id + "/" + Created; } }
        internal static Member Read(Native.Entry e)
        {
            using (Handle h = Native.OpenProcess(Native.Query, false, e.Id))
            {
                string path = Native.ImagePath(h);
                long start, end, kernel, user;
                if (!Native.Eligible(h, e.Id, path) || !Native.GetProcessTimes(h, out start, out end, out kernel, out user) || end != 0) return null;
                Native.Transfers transfers;
                long io = Native.GetProcessIoCounters(h,out transfers) ? (long)(transfers.ReadBytes+transfers.WriteBytes) : -1;
                return new Member { Io=io, Id = e.Id, Parent = e.Parent, Created = start, Time = kernel + user,
                    Path = path, Bytes = Native.WorkingSet(h) };
            }
        }
        internal Handle Acquire(uint rights)
        {
            Handle h = Native.OpenProcess(Native.Query | rights, false, Id);
            long start, end, k, u;
            string path = Native.ImagePath(h);
            if (String.Equals(Path, path, StringComparison.OrdinalIgnoreCase) && Native.Eligible(h, Id, path)
                && Native.GetProcessTimes(h, out start, out end, out k, out u) && start == Created && end == 0) return h;
            h.Dispose();
            return null;
        }
    }

    internal sealed class Group
    {
        internal string Path, Key;
        internal string Name { get { return System.IO.Path.GetFileNameWithoutExtension(Path); } }
        internal readonly List<Member> Roots = new List<Member>(), Members = new List<Member>();
        internal bool Transferring;
        internal long Bytes;
        internal double Cpu = -1;
    }

    internal sealed class Scanner
    {
        private Dictionary<string, Member> previous = new Dictionary<string, Member>();
        private ulong clock;
        private static readonly HashSet<string> TrayApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "chrome.exe","msedge.exe","firefox.exe","brave.exe","ChatGPT.exe","Weixin.exe","WeChat.exe",
            "QQ.exe","Telegram.exe","Discord.exe","Spotify.exe","slack.exe","Notion.exe","Obsidian.exe"
        };
        internal List<Group> Scan(ulong time)
        {
            Windows windows = new Windows();
            List<Native.Entry> entries = Native.Entries();
            if(!windows.Valid) return new List<Group>();
            HashSet<string> names = new HashSet<string>(entries.Where(e => windows.Min.Contains(e.Id) || windows.Open.Contains(e.Id) || TrayApps.Contains(e.Name))
                .Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            List<Group> result = new List<Group>();
            Dictionary<string,Member> next = new Dictionary<string,Member>();
            foreach (var bin in entries.Where(e => names.Contains(e.Name)).Select(Member.Read).Where(p => p != null)
                .GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase))
            {
                Group g = new Group { Path = bin.Key };
                g.Roots.AddRange(bin.Where(p => windows.Min.Contains(p.Id) || windows.Open.Contains(p.Id)).OrderBy(p => p.Id));
                if(TrayApps.Contains(System.IO.Path.GetFileName(g.Path))) {
                    g.Roots.Clear();
                    g.Roots.AddRange(bin.OrderBy(p=>p.Id));
                }
                if (g.Roots.Count == 0) continue;
                g.Key = String.Join(";", g.Roots.Select(p => p.Key));
                g.Members.AddRange(g.Roots);
                HashSet<int> included = new HashSet<int>(g.Roots.Select(m => m.Id));
                foreach (Member p in bin.OrderBy(p => p.Created))
                    if (!included.Contains(p.Id) && included.Contains(p.Parent)
                        && g.Members.Any(parent => parent.Id == p.Parent && parent.Created <= p.Created))
                    {
                        g.Members.Add(p);
                        included.Add(p.Id);
                    }

                g.Bytes = g.Members.All(p => p.Bytes < 0) ? -1 : g.Members.Sum(p => Math.Max(p.Bytes, 0));
                long delta = 0;
                bool matched = false;
                foreach (Member p in g.Members)
                {
                    Member old;
                    if (previous.TryGetValue(p.Key, out old) && old.Time <= p.Time && time > clock && clock>0)
                    {
                        matched = true;
                        delta += p.Time - old.Time;
                        p.Cpu=Math.Min(100,100.0*(p.Time-old.Time)/(time-clock));
                        if (old.Io>=0 && p.Io-old.Io>8L*1024*1024) g.Transferring=true;
                    }
                    next[p.Key] = p;
                }
                if (matched && time > clock && clock > 0)
                    g.Cpu = Math.Min(100, 100.0 * delta / (time - clock));
                result.Add(g);
            }
            previous = next;
            clock = time;
            return result;
        }
    }
}
