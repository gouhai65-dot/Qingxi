using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Controls;

using System.IO;
using System.Collections.Generic;
namespace QingXi
{
    internal class Preview
    {
        private static void Snap(View v,double dpi,int w,int h,string file)
        {
            FrameworkElement body=(FrameworkElement)v.Window.Tag;
            Border page=new Border { Child=body, Background=v.Window.Background, Width=w, Height=h };
            page.Measure(new Size(w,h));page.Arrange(new Rect(0,0,w,h));page.UpdateLayout();
            var bmp=new RenderTargetBitmap((int)Math.Round(w*dpi/96),(int)Math.Round(h*dpi/96),dpi,dpi,PixelFormats.Pbgra32);
            bmp.Render(page); page.Child=null;
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using(var output=File.Create(file))png.Save(output);
            Console.WriteLine("{0} x {1} at {2} actual {3}x{4} buttons {5}/{6}",w,h,dpi,body.ActualWidth,body.ActualHeight,v.Pause.ActualWidth,v.Run.ActualWidth);
            if(v.Pause.ActualWidth<88 || v.Run.ActualWidth<100) throw new Exception("Buttons did not measure");
        }
        private static Group Demo(int id,string title,int mb,double cpu,int count)
        {
            var g=new Group {Path=@"C:\QingXiPreview\"+title+".exe",Bytes=mb*1048576L,Cpu=cpu,Key=id.ToString()};
            for(int i=0;i<count;i++)
                g.Members.Add(new Member {Id=id+i,Created=1,Path=g.Path,Cpu=-1,Bytes=-1});
            return g;
        }
        [STAThread] static int Main()
        {
            try {
                var app=new Application();
                using(var model=new Engine())
                {
                    var view=new View(model);
                    // Illustrative data only. No real app enumeration, process targets or tuning.
                    var list=new List<Group> {
                        Demo(10001,"星河浏览器",1484,2.8,12), Demo(20001,"墨卷笔记",762,0.5,5),
                        Demo(30001,"云盘同步",513,1.6,3), Demo(40001,"轻听音乐",286,0.7,4),
                        Demo(50001,"设计工作台",192,0.2,2), Demo(60001,"日历",68,0,1)
                    };
                    list[2].Transferring=true;
                    list[2].IoRate=8.4*1048576;
                    model.Excluded.Add(list[4].Path);
                    var frame=new Frame { Groups=list, Sample=new Sample {TotalBytes=16L<<30},Audio=new HashSet<int>{40001}};
                    double start=Engine.Now-60;
                    var rng=new Random(412);
                    for(int i=0;i<=30;i++)
                    {
                        double level=79+3*Math.Sin(i/7.0)+rng.NextDouble()*1.4-(i>=20?6:0);
                        frame.Sample.MemoryPercent=i==30?71:level;
                        frame.Sample.AvailableBytes=(long)((1-frame.Sample.MemoryPercent/100)*frame.Sample.TotalBytes);
                        frame.Sample.CpuPercent=i==30?24:18+13*rng.NextDouble()+(i>8 && i<14?26:0);
                        model.Step(frame,false,start+2*i);
                        if(i==30) model.Focus(10001,list);
                        view.Update(frame,start+2*i);
                    }
                    view.Window.Tag=view.Window.Content;
                    ((FrameworkElement)view.Window.Tag).Resources.MergedDictionaries.Add(view.Window.Resources);
                    view.Window.Content=null;
                    Snap(view,120,850,676,"preview.png");
                    var filter=(TextBox)view.Window.FindName("Filter");
                    var tally=(TextBlock)view.Window.FindName("Tally");
                    filter.Text="笔记";
                    if(!tally.Text.StartsWith("1 / 6")) throw new Exception("App filter");
                    filter.Text="已排除";
                    if(!tally.Text.StartsWith("1 / 6")) throw new Exception("Status filter");
                    filter.Clear();
                    ((Button)view.Window.FindName("SortCpu")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    model.Pause(true);view.DrawStatus();
                    Snap(view,144,704,446,"v2-150.png");
                    model.Pause(false);view.DrawStatus();
                    Snap(view,96,860,630,"v2-100.png");
                    view.Window.Close();
                }
                GC.KeepAlive(app);
                return 0;
            }
            catch(Exception e){Console.WriteLine(e);return 1;}
        }
    }
}
