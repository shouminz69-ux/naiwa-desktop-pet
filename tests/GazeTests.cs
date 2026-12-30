using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Reflection;
using System.IO;

class TestGaze {
 static void Assert(bool b,string msg) {if(!b)throw new Exception(msg);}
 static int Probe(Frog w,int dx,int dy,long t) {
   var center=w.Eyes;
   for(int k=0;k<8;k++)w.TickAt(new Point(center.X+dx,center.Y+dy),t+k*22);
   return w.LastFrame;
 }
 static void Test(Frog w) {
    Assert(w.Handle!=IntPtr.Zero,"window creation");
    w.Location=new Point(-3200,-1660);
    for(int key=0;key<16;key++) Assert(w.HasFrame(72+key),"direction asset");
    foreach(var a in Frog.Actions) foreach(int key in a.Frames) Assert(w.HasFrame(key),"action asset");
    var v=new[]{new Point(0,-550),new Point(118,-285),new Point(100,-100),new Point(285,-118),new Point(700,0),new Point(285,118),new Point(100,100),new Point(118,285),new Point(0,500),new Point(-118,285),new Point(-100,100),new Point(-285,118),new Point(-900,0),new Point(-285,-118),new Point(-100,-100),new Point(-118,-285)};
    long t=1000;
    foreach(double z in new double[]{1.0,.65,1.5,2.0}) {
      w.Size=new Size((int)Math.Round(192*z),(int)Math.Round(208*z));
      typeof(Frog).GetMethod("FlushSurfaces",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(w,null);
      for(int i=0;i<16;i++) {
          int found=Probe(w,v[i].X,v[i].Y,t);t+=300;
          Assert(found==72+i,"angle "+i+" showed "+found);
      }
      Assert(Probe(w,0,-200,t+=300)==72,"wraparound");
      Assert(Probe(w,200,0,t+=300)==76,"right");
      Assert(Probe(w,-200,0,t+=300)==84,"left");
      Assert(Probe(w,0,-2,t+=300)<6,"neutral");
    }
    foreach(Clip a in Frog.Actions) {
      w.Play(a); int dt=0;
      for(int j=0;j<a.Times.Length;j++) {
          Assert(a.At(dt)==a.Frames[j],"clip timing boundary");
          dt+=a.Times[j];
      }
      Assert(Probe(w,-500,-500,t+=4000)==86,"gaze resumption");
    }
    Assert(Gaze.Direction(20,-100,0,1)==0,"stability at boundary");
    Assert(Gaze.Direction(27,-100,0,1)==1,"advance after boundary");
    Assert(Gaze.Direction(10,5,-1,1)==-1,"no jump in neutral zone");
    Assert(Gaze.Direction(10,5,4,1)==5,"still tracking");
    Console.WriteLine("OK: 64 direction checks, four scales including negative origins, wrap, reversal, center, action assets/timing, gaze resumption, hysteresis. Native layered-window draws passed.");
 }
 [STAThread] static int Main() {
    try {
      Application.EnableVisualStyles();
      using(Frog f=new Frog()) Test(f);
      return 0;
    } catch(Exception e) {Console.WriteLine(e);return 1;}
 }
}
