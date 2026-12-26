using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;

namespace QingXi
{
    internal class BudgetCheck
    {
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessDefaultCpuSets(Handle h,[Out] uint[] ids,uint n,out uint used);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetProcessDefaultCpuSets(Handle h,[In] uint[] ids,uint n);
        static void Assert(bool b, string tag)
        {
            if (!b) throw new Exception("FAIL "+tag);
            Console.WriteLine("PASS "+tag);
        }
        static uint[] Get(Handle h)
        {
            uint[] ids = new uint[64]; uint used;
            if(!GetProcessDefaultCpuSets(h,ids,64,out used)) throw new Exception("query");
            return ids.Take((int)used).OrderBy(i=>i).ToArray();
        }
        static void Benchmark()
        {
            var threads = new Thread[Math.Min(Environment.ProcessorCount / 2, 8)];
            var signal = new ManualResetEvent(false);
            long end=0;
            for (int i=0;i<threads.Length;i++) {
                threads[i] = new Thread(delegate() {
                    signal.WaitOne();
                    while(Stopwatch.GetTimestamp()<end) Thread.SpinWait(250);
                });
                threads[i].Start();
            }
            var own=Process.GetCurrentProcess();
            var before=own.TotalProcessorTime;
            long start=Stopwatch.GetTimestamp();
            end=start+Stopwatch.Frequency*450/1000;
            signal.Set();
            foreach(var t in threads) t.Join();
            var delta=own.TotalProcessorTime-before;
            double ms=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            Console.WriteLine("{0} threads, {1:F0}ms wall {2:F0}ms CPU = {3:F1}% host",threads.Length,ms,delta.TotalMilliseconds,100*delta.TotalMilliseconds/ms/Environment.ProcessorCount);
        }
        static void Bench(Process p)
        {
            p.StandardInput.WriteLine("run");
            Console.WriteLine(p.StandardOutput.ReadLine());
        }
        static int Main(string[] args)
        {
            if(args.Length>0) {
                Console.WriteLine("ready");
                while(Console.ReadLine()=="run") Benchmark();
                return 0;
            }
            var ps=new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"fixture") {
                CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden,
                UseShellExecute=false,RedirectStandardInput=true, RedirectStandardOutput=true
            };
            using(var child=Process.Start(ps))
            using(var h=Native.OpenProcess(Native.Query|Native.Change,false,child.Id))
            {
                try {
                    Assert(child.StandardOutput.ReadLine()=="ready","ready");
                    var budget=new CpuBudget();
                    var hard=child.ProcessorAffinity;
                    Console.WriteLine("processor count {0} affinity {1:X}",Environment.ProcessorCount,hard.ToInt64());
                    Assert(!h.IsInvalid && Get(h).Length==0,"baseline");
                    Assert(!budget.Apply(null) && budget.Restore(null),"no null process");
                    Assert(budget.Apply(h) && budget.Active,"apply selected CPU sets");
                    var selected=Get(h);
                    Console.WriteLine("selected ids "+string.Join(", ",selected));
                    Assert(selected.Length==budget.Width && selected.Length==Environment.ProcessorCount/4,"width");
                    Assert(budget.Apply(h) && Get(h).SequenceEqual(selected),"idempotent apply");
                    child.Refresh();
                    Assert(child.ProcessorAffinity==hard,"affinity unchanged");
                    Assert(budget.Restore(h) && budget.Restore(h) && Get(h).Length==0 && !budget.Active,"restore repeated");
                    Bench(child);
                    Assert(budget.Apply(h),"new lease");
                    Bench(child);
                    Assert(budget.Restore(h),"restore defaults");
                    child.ProcessorAffinity=new IntPtr(hard.ToInt64() & ~1L);
                    Assert(!budget.Apply(h) && Get(h).Length==0,"nondefault hard affinity respected");
                    child.ProcessorAffinity=hard;
                    Assert(SetProcessDefaultCpuSets(h,selected,1),"fixture custom budget");
                    Assert(!budget.Apply(h) && Get(h).Length==1,"original CPU set left alone");
                    Assert(SetProcessDefaultCpuSets(h,null,0) && budget.Apply(h),"configure fixture again");
                    Assert(SetProcessDefaultCpuSets(h,selected,1) && budget.Restore(h) && Get(h).Length==1 && !budget.Active,"external override preserved");
                    Assert(SetProcessDefaultCpuSets(h,null,0) && !budget.Apply(h),"external owner respected");
                    var final=new CpuBudget();
                    Assert(final.Apply(h),"apply before exit");
                    child.StandardInput.Close();
                    Assert(child.WaitForExit(3000) && final.Restore(h) && !final.Active,"child exit");
                    return 0;
                } catch(Exception e) { Console.WriteLine(e); return 1; }
                finally { if(!child.HasExited) child.StandardInput.Close(); child.WaitForExit(3000); }
            }
        }
    }
}
