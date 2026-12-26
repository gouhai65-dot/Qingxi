using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
        [STAThread] static int Main()
        {
            try {
                var app=new Application();
                using(var model=new Engine())
                {
                    var view=new View(model);
                    var obs=new Observer();
                    view.Window.Tag=view.Window.Content;
                    ((FrameworkElement)view.Window.Tag).Resources.MergedDictionaries.Add(view.Window.Resources);
                    view.Window.Content=null;
                    double start=Engine.Now;
                    for(int i=0;i<5;i++) {
                        var f=Task.Run(()=>obs.Read()).Result;
                        // Keep the preview inside startup observation. No tuning, even on a slow host.
                        if(Engine.Now-start>=11) throw new Exception("Preview timed out");
                        model.Step(f,false,Math.Min(10,Engine.Now-start));
                        view.Update(f);
                        if(i<4)Thread.Sleep(2000);
                        else Console.WriteLine("Observed groups "+f.Groups.Count+"; audio readable "+(f.Audio!=null));
                    }
                    Snap(view,120,850,630,"v2-125.png");
                    Snap(view,120,850,630,"v2-125.png");
                    ((Button)view.Window.FindName("SortCpu")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    model.Pause(true);view.DrawStatus();
                    Snap(view,144,704,452,"v2-150.png");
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
