using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

static class Native {
 [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
 [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr p);
 [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr p);
 [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr p,out Caps c);
 [StructLayout(LayoutKind.Sequential)] public struct Caps {
  public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
  [MarshalAs(UnmanagedType.ByValArray,SizeConst=17)] public ushort[] Reserved;
  public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
  public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
  public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
 }
 [DllImport("setupapi.dll",SetLastError=true)] public static extern IntPtr SetupDiGetClassDevs(ref Guid g,IntPtr e,IntPtr w,uint flags);
 [DllImport("setupapi.dll",SetLastError=true)] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set,IntPtr dev,ref Guid g,uint index,ref InterfaceData data);
 [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Auto)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set,ref InterfaceData data,IntPtr detail,uint size,out uint needed,IntPtr info);
 [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
 [StructLayout(LayoutKind.Sequential)] public struct InterfaceData { public int cbSize; public Guid guid; public int flags; public IntPtr reserved; }
 [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Auto)] public static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sec,uint creation,uint flags,IntPtr template);
 [StructLayout(LayoutKind.Sequential)] public struct POINT {public int X,Y; public POINT(int x,int y){X=x;Y=y;}}
 [StructLayout(LayoutKind.Sequential)] public struct SIZE {public int W,H; public SIZE(int w,int h){W=w;H=h;}}
 [StructLayout(LayoutKind.Sequential,Pack=1)] public struct BLEND {public byte Op,Flags,Alpha,Format;}
 [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
 [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h,IntPtr dc);
 [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
 [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
 [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
 [DllImport("user32.dll",SetLastError=true)] public static extern bool UpdateLayeredWindow(IntPtr h,IntPtr screen,ref POINT dest,ref SIZE size,IntPtr source,ref POINT origin,uint key,ref BLEND blend,uint flags);
 [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h,int index,IntPtr value);
 [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h,ref Point p);
 [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
 [DllImport("user32.dll",SetLastError=true)] public static extern IntPtr SetParent(IntPtr child,IntPtr parent);
 [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr child);
 [DllImport("user32.dll",EntryPoint="GetWindowLongW")] public static extern int GetWindowLong(IntPtr h,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)] public static extern int SetWindowLong(IntPtr h,int index,int value);
 [DllImport("user32.dll",SetLastError=true)] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
 [DllImport("user32.dll",CharSet=CharSet.Auto)] public static extern IntPtr FindWindow(string cls,string title);
 [DllImport("user32.dll",CharSet=CharSet.Auto)] public static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [StructLayout(LayoutKind.Sequential)] public struct RECT {public int Left,Top,Right,Bottom;}
}
class TaskbarBattery : Form {
 int? level; bool charging; int? keyboardLevel; bool keyboardCharging; System.Windows.Forms.Timer positionTimer; readonly Color background=SystemUsesLightTheme()?Color.FromArgb(229,237,248):Color.FromArgb(32,32,32);

 static bool SystemUsesLightTheme() { try { using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return key!=null && Convert.ToInt32(key.GetValue("SystemUsesLightTheme",1))!=0; } catch {return true;} }
 public TaskbarBattery(ContextMenuStrip menu) {
  FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true; StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; BackColor=Color.Black;
  DoubleBuffered=true; ClientSize=new Size(118,32); ContextMenuStrip=menu;
  positionTimer=new System.Windows.Forms.Timer {Interval=2000}; positionTimer.Tick+=(s,e)=>PositionOnTaskbar(); positionTimer.Start(); PositionOnTaskbar();
 }
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams {get {var p=base.CreateParams; p.ExStyle|=0x08000000|0x80|0x00080000; return p;}}
 static int DeviceWidth(int? value,bool charge,bool isKeyboard=false) {return (value.HasValue && value.Value>=100?62:52)+(value.HasValue && charge?12:0)+(isKeyboard?10:0);}
 public void SetBattery(int? value,bool charge) {level=value; charging=value.HasValue && charge; UpdateBatteryDisplay();}
 public void SetKeyboardBattery(int? value,bool charge) {keyboardLevel=value; keyboardCharging=value.HasValue && charge; UpdateBatteryDisplay();}
 void UpdateBatteryDisplay() {PositionOnTaskbar(); if(IsHandleCreated) RenderWidget();}
 void PositionOnTaskbar() {
  IntPtr bar=Native.FindWindow("Shell_TrayWnd",null); Native.RECT b; if(bar==IntPtr.Zero||!Native.IsWindowVisible(bar)||!Native.GetWindowRect(bar,out b)) {Hide();return;}
  int height=b.Bottom-b.Top; if(height<24||height>120) {Hide();return;}
  IntPtr tray=Native.FindWindowEx(bar,IntPtr.Zero,"TrayNotifyWnd",null); Native.RECT t; int right=b.Right-250;
  if(tray!=IntPtr.Zero && Native.GetWindowRect(tray,out t) && t.Left>b.Left && t.Left<b.Right) right=t.Left+2;
  if(!Visible)Show();

  int keyboardWidth=DeviceWidth(keyboardLevel,keyboardCharging,true), mouseWidth=DeviceWidth(level,charging);
  int horizontalWidth=keyboardWidth+4+mouseWidth;
  int width=horizontalWidth, displayHeight=32;
  // Keep both devices on one row at the right edge as requested.

  bool layoutChanged=Width!=width || Height!=displayHeight;
  if(Width!=width || Height!=displayHeight) ClientSize=new Size(width,displayHeight);
  // An owned popup stays above the taskbar; XAML composition hides foreign child windows.
  if(IntPtr.Size==8) Native.SetWindowLongPtr(Handle,-8,bar); else Native.SetWindowLong(Handle,-8,bar.ToInt32());
  int x=Math.Max(b.Left,right-Width); int y=b.Bottom-Math.Min(height,48)/2-Height/2;
  Native.RECT previous; Native.GetWindowRect(Handle,out previous);
  Native.SetWindowPos(Handle,new IntPtr(-1),x,y,Width,Height,0x0010|0x0040);
  if(previous.Left!=x || previous.Top!=y || layoutChanged || !rendered) RenderWidget();
 }
 bool rendered;
 static void DrawDevice(Graphics g,int? value,bool charge,bool isKeyboard,int width) {
  var state=g.Save();
  bool light=SystemUsesLightTheme();
  Color color=!value.HasValue?(light?Color.FromArgb(100,110,120):Color.FromArgb(170,180,190)):
    value.Value<=20?Color.FromArgb(255,88,94):
    value.Value<=50?(light?Color.FromArgb(175,118,15):Color.FromArgb(255,195,92)):
    light?Color.FromArgb(25,130,85):Color.FromArgb(139,220,180);
  if(charge && value.HasValue) {
   PointF[] bolt={new PointF(7,7),new PointF(1.5f,17),new PointF(5.5f,17),new PointF(3.5f,25),new PointF(10,14),new PointF(6,14)};
   using(var fill=new SolidBrush(light?Color.FromArgb(190,130,10):Color.FromArgb(255,205,100))) g.FillPolygon(fill,bolt);
   g.TranslateTransform(12,0);
  }
  if(isKeyboard) {
   using(var outline=new Pen(color,1.5f)) using(var shape=new GraphicsPath()) {
    shape.AddArc(2,7,5,5,180,90); shape.AddArc(21,7,5,5,270,90); shape.AddArc(21,20,5,5,0,90); shape.AddArc(2,20,5,5,90,90); shape.CloseFigure(); g.DrawPath(outline,shape);
    g.DrawLine(outline,8,22,20,22);
   }
   using(var fill=new SolidBrush(color)) {
    for(int row=0;row<2;row++) for(int col=0;col<5;col++) g.FillRectangle(fill,5+col*3.9f,11+row*4,2,2);
   }
  } else {
   using(var body=new GraphicsPath()) {
    body.AddArc(3.5f,6.5f,13,13,180,180); body.AddLine(16.5f,13,16.5f,19); body.AddArc(3.5f,12.5f,13,13,0,180); body.CloseFigure();
    using(var outline=new Pen(color,1.6f)) g.DrawPath(outline,body);
   }
   using(var wheel=new GraphicsPath()) {
    wheel.AddArc(8.5f,10,3,3,180,180); wheel.AddArc(8.5f,12,3,3,0,180); wheel.CloseFigure();
    using(var fill=new SolidBrush(color)) g.FillPath(fill,wheel);
   }
  }
  string text=value.HasValue?value.Value.ToString()+"%":"--%";
  using(var font=new Font("Segoe UI Semibold",13,FontStyle.Regular,GraphicsUnit.Pixel)) using(var brush=new SolidBrush(color)) using(var format=new StringFormat(StringFormat.GenericTypographic)) {
   format.FormatFlags|=StringFormatFlags.NoWrap; format.LineAlignment=StringAlignment.Center;
   int textX=isKeyboard?32:22;
   g.DrawString(text,font,brush,new RectangleF(textX,0,width-textX-(charge?12:0),32),format);
  }
  g.Restore(state);
 }
 void RenderWidget() {
  using(var bitmap=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
   using(var g=Graphics.FromImage(bitmap)) {
    g.Clear(Color.Transparent); g.SmoothingMode=SmoothingMode.AntiAlias; g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
    int keyboardWidth=DeviceWidth(keyboardLevel,keyboardCharging,true);
    DrawDevice(g,keyboardLevel,keyboardCharging,true,keyboardWidth);
    g.TranslateTransform(keyboardWidth+4,0);
    DrawDevice(g,level,charging,false,DeviceWidth(level,charging));
   }
   IntPtr screen=Native.GetDC(IntPtr.Zero), memory=IntPtr.Zero, handle=IntPtr.Zero, old=IntPtr.Zero;
   try {
    memory=Native.CreateCompatibleDC(screen); handle=bitmap.GetHbitmap(Color.FromArgb(0)); old=Native.SelectObject(memory,handle);
    Native.RECT rect; Native.GetWindowRect(Handle,out rect);
    var position=new Native.POINT(rect.Left,rect.Top); var origin=new Native.POINT(0,0); var size=new Native.SIZE(Width,Height);
    var blend=new Native.BLEND {Op=0,Flags=0,Alpha=255,Format=1};
    rendered=Native.UpdateLayeredWindow(Handle,screen,ref position,ref size,memory,ref origin,0,ref blend,2);
   } finally {
    if(old!=IntPtr.Zero) Native.SelectObject(memory,old);
    if(handle!=IntPtr.Zero) Native.DeleteObject(handle);
    if(memory!=IntPtr.Zero) Native.DeleteDC(memory);
    if(screen!=IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero,screen);
   }
  }
 }
 protected override void Dispose(bool disposing) {if(disposing)positionTimer.Dispose(); base.Dispose(disposing);}
}
class BatteryApp : ApplicationContext {
 TaskbarBattery widget; BatteryMonitor monitor; BatteryMonitor keyboardMonitor; bool closing; ToolStripMenuItem startup;
 const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run"; const string RunName = "Mouse9804Battery";
 public BatteryApp() {
  var menu=new ContextMenuStrip(); menu.Items.Add("立即刷新",null,(s,e)=>RefreshBattery()); startup=new ToolStripMenuItem("开机自启动"); startup.Click+=(s,e)=>ToggleStartup(); menu.Items.Add(startup); menu.Opening+=(s,e)=>UpdateStartup(); menu.Items.Add("退出",null,(s,e)=>ExitThread());
  widget=new TaskbarBattery(menu); SetStatus(null,false,"正在查找鼠标");
  var context=SynchronizationContext.Current;
  monitor=new BatteryMonitor((level,charge)=>context.Post(_=> {if(!closing) SetStatus(level,charge,"");},null));
  keyboardMonitor=new BatteryMonitor((level,charge)=>context.Post(_=> {if(!closing) widget.SetKeyboardBattery(level,charge);},null),true);
 }
 void SetStatus(int? value,bool charge,string message) { widget.SetBattery(value,charge); }
 void UpdateStartup() {
  try { using(var key=Registry.CurrentUser.OpenSubKey(RunKey)) { string v=key==null?null:key.GetValue(RunName) as string; startup.Checked=String.Equals(v,"\""+Application.ExecutablePath+"\"",StringComparison.OrdinalIgnoreCase); } }
  catch(Exception) { startup.Checked=false; }
 }
 void ToggleStartup() {
  try { using(var key=Registry.CurrentUser.CreateSubKey(RunKey)) { if(startup.Checked) key.DeleteValue(RunName,false); else key.SetValue(RunName,"\""+Application.ExecutablePath+"\""); } UpdateStartup(); }
  catch(Exception ex) { MessageBox.Show("无法更改开机自启动："+ex.Message,"鼠标电量",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
 }
 void RefreshBattery() { if(monitor!=null) monitor.Refresh(); if(keyboardMonitor!=null) keyboardMonitor.Refresh(); }
 protected override void ExitThreadCore() { closing=true; if(monitor!=null) monitor.Dispose(); if(keyboardMonitor!=null) keyboardMonitor.Dispose(); widget.Dispose(); base.ExitThreadCore(); }
 static void ClosePreviousInstances() {
  string directory=AppDomain.CurrentDomain.BaseDirectory;
  int ownId=Process.GetCurrentProcess().Id;
  foreach(string name in new[]{"MouseBatteryEmbedded","KeyboardMouseBattery"}) {
   foreach(Process process in Process.GetProcessesByName(name)) using(process) {
    if(process.Id==ownId) continue;
    try {
     string path=process.MainModule.FileName;
     string expected=Path.Combine(directory,name+".exe");
     if(!String.Equals(path,expected,StringComparison.OrdinalIgnoreCase)) continue;
     process.Kill();
     if(!process.WaitForExit(5000)) throw new InvalidOperationException("旧程序未能退出。");
    } catch(InvalidOperationException) { if(!process.HasExited) throw; }
   }
  }
 }
 [STAThread] static void Main() {
  Native.SetProcessDPIAware();
  using(var launcher=new Mutex(false,"Local\\KeyboardMouseBatteryLauncher")) {
   bool locked=false;
   try {
    try {locked=launcher.WaitOne(5000);} catch(AbandonedMutexException) {locked=true;}
    if(!locked) throw new InvalidOperationException("另一个启动操作尚未完成。");
    ClosePreviousInstances();
    bool first;
    using(var mutex=new Mutex(true,"Mouse9804BatteryTray",out first)) {
     if(!first) throw new InvalidOperationException("旧程序仍在运行，请先退出后重试。");
     launcher.ReleaseMutex(); locked=false;
     Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new BatteryApp());
    }
   } catch(Exception ex) { MessageBox.Show("无法重新启动键鼠电量显示："+ex.Message,"键鼠电量",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
   finally {if(locked) launcher.ReleaseMutex();}
  }
 }
}
