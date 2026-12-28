using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        internal long Created, Time, Bytes, Io, IoDelta = -1;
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
                long io = Native.GetProcessIoCounters(h, out transfers) && transfers.ReadBytes <= long.MaxValue
                    && transfers.WriteBytes <= (ulong)long.MaxValue - transfers.ReadBytes
                    ? (long)(transfers.ReadBytes + transfers.WriteBytes) : -1;
                if (start <= 0 || kernel < 0 || user < 0 || kernel > long.MaxValue - user) return null;
                return new Member { Io = io, Id = e.Id, Parent = e.Parent, Created = start, Time = kernel + user,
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
        internal double Cpu = -1, IoRate = -1;
    }

    internal sealed class Scanner
    {
        private Dictionary<int, Member> previous;
        private Dictionary<string, Member> anchors = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        private ulong clock;
        private long stamp, rateTicks;
        private static readonly HashSet<string> TrayApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "chrome.exe","msedge.exe","firefox.exe","brave.exe","ChatGPT.exe","Weixin.exe","WeChat.exe",
            "QQ.exe","Telegram.exe","Discord.exe","Spotify.exe","slack.exe","Notion.exe","Obsidian.exe"
        };
        internal List<Group> Scan(ulong time)
        {
            long now = Stopwatch.GetTimestamp();
            Windows windows = new Windows();
            List<Group> result = new List<Group>();
            if (!windows.Valid)
            {
                previous = null;
                anchors.Clear();
                return result;
            }
            List<Native.Entry> entries = Native.Entries();
            HashSet<string> names = new HashSet<string>(entries.Where(e => windows.Min.Contains(e.Id) || windows.Open.Contains(e.Id) || TrayApps.Contains(e.Name))
                .Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var bin in entries.Where(e => names.Contains(e.Name)).Select(Member.Read).Where(p => p != null)
                .GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase))
            {
                Group g = new Group { Path = bin.Key };
                bool tray = TrayApps.Contains(System.IO.Path.GetFileName(g.Path));
                g.Roots.AddRange(bin.Where(p => tray || windows.Min.Contains(p.Id) || windows.Open.Contains(p.Id)));
                if (g.Roots.Count == 0) continue;
                g.Members.AddRange(g.Roots);
                if (!tray && g.Roots.Count < bin.Count())
                {
                    // Follow only same-image children of a window owner. A reused parent ID
                    // cannot adopt an older process.
                    var children = bin.ToLookup(p => p.Parent);
                    var included = new HashSet<int>(g.Roots.Select(p => p.Id));
                    for (int i = 0; i < g.Members.Count; i++)
                    {
                        Member parent = g.Members[i];
                        foreach (Member child in children[parent.Id])
                            if (parent.Created <= child.Created && included.Add(child.Id)) g.Members.Add(child);
                    }
                }

                g.Bytes = g.Members.All(p => p.Bytes < 0) ? -1 : g.Members.Sum(p => Math.Max(p.Bytes, 0));
                result.Add(g);
            }
            UpdateRates(result, time, now);
            return result;
        }

        internal void UpdateRates(List<Group> groups, ulong time, long now)
        {
            long ticks = now - stamp;
            bool continuous = previous != null && ticks >= 0 && ticks <= Meter.MaxInterval && time >= clock;
            // A manual refresh can follow the periodic timer almost immediately.
            // Retain the previous interval and reuse rates only for surviving members.
            bool reuse = continuous && ticks < Meter.Interval;
            if (!reuse) rateTicks = continuous ? ticks : 0;
            var next = reuse ? previous : new Dictionary<int, Member>();
            var nextAnchors = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
            foreach (Group g in groups)
            {
                // Browser tabs come and go. Keep one surviving root as the observation key.
                Member anchor, oldAnchor;
                anchors.TryGetValue(g.Path, out oldAnchor);
                anchor = oldAnchor == null ? null :
                    g.Roots.Find(p => p.Id == oldAnchor.Id && p.Created == oldAnchor.Created);
                if (anchor == null) anchor = g.Roots.OrderBy(p => p.Created).ThenBy(p => p.Id).First();
                nextAnchors[g.Path] = anchor;
                g.Key = anchor.Key;

                g.Cpu = g.IoRate = -1;
                double transferred = -1;
                foreach (Member p in g.Members)
                {
                    Member old;
                    p.Cpu = -1;
                    p.IoDelta = -1;
                    if (continuous && previous.TryGetValue(p.Id, out old) && old.Created == p.Created
                        && String.Equals(old.Path, p.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        if (clock > 0 && old.Time >= 0 && p.Time >= old.Time)
                        {
                            if (reuse) p.Cpu = old.Cpu;
                            else if (time > clock) p.Cpu = Math.Min(100, 100.0 * (p.Time - old.Time) / (time - clock));
                        }
                        if (old.Io >= 0 && p.Io >= old.Io)
                            p.IoDelta = reuse ? old.IoDelta : p.Io - old.Io;
                    }
                    if (p.Cpu >= 0) g.Cpu = Math.Min(100, Math.Max(0, g.Cpu) + p.Cpu);
                    if (p.IoDelta >= 0) transferred = Math.Max(0, transferred) + p.IoDelta;
                    if (!reuse) next[p.Id] = p;
                }
                if (rateTicks > 0 && transferred >= 0) g.IoRate = transferred * Stopwatch.Frequency / rateTicks;
                g.Transferring = g.IoRate >= 4 * 1024 * 1024;
            }
            anchors = nextAnchors;
            if (reuse) return;
            previous = next;
            clock = time;
            stamp = now;
        }
    }
}
