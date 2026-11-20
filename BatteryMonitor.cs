using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

// Brief radio/sleep delays must not erase a valid reading. Never keep stale data indefinitely.
sealed class BatteryStatus {
 readonly Action<int?,bool> changed;
 readonly Func<DateTime> now;
 int? level; bool charging; DateTime lastReceived=DateTime.MinValue;
 internal BatteryStatus(Action<int?,bool> callback,Func<DateTime> clock) {changed=callback; now=clock;}
 internal void Accept(int value,bool charge) {
  lastReceived=now(); bool update=level!=value || charging!=charge;
  level=value; charging=charge; if(update) changed(level,charging);
 }
 internal void Unavailable(bool deviceRemoved) {
  if(level.HasValue && (deviceRemoved || now()-lastReceived>=TimeSpan.FromSeconds(120))) {
   level=null; charging=false; changed(null,false);
  }
 }
}

// Notice a newly enumerated wired interface while the 2.4G receiver remains present.
sealed class KeyboardInterfaceTracker {
 readonly string current;
 HashSet<string> previous;
 internal KeyboardInterfaceTracker(string selected,IEnumerable<string> paths) {
  current=selected; previous=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
 }
 internal bool Update(IEnumerable<string> paths,out string preferred) {
  var next=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
  foreach(string path in next) if(!previous.Contains(path)) {previous=next; preferred=path; return true;}
  bool removed=!next.Contains(current); previous=next; preferred=null; return removed;
 }
 internal static bool Contains(IEnumerable<string> paths,string path) {
  foreach(string item in paths) if(String.Equals(item,path,StringComparison.OrdinalIgnoreCase)) return true;
  return false;
 }
}

// Keep an overlapped input read alive for both responses and unsolicited B7 reports.
sealed class BatteryMonitor : IDisposable {
 readonly ManualResetEvent stop=new ManualResetEvent(false);
 readonly AutoResetEvent refresh=new AutoResetEvent(false);
 readonly Thread worker;
 readonly BatteryStatus status;
 readonly string logPath;
 readonly bool keyboard;
 string preferredPath;
 bool keyboardRescanNow;
 static readonly byte[] QueryPacket={0x5c,0x04,0x00,0x94,0xb7,0xff,0xff,0xff};
 static readonly byte[] SyncPacket={0x5c,0x01,0x01,0x92,0xff};
 // Keyboard: head, data length, command, subcommand, device type, checksum, data.
 static readonly byte[] KeyboardSyncPacket={0x43,0x04,0x00,0x01,0x00,0x01,0x49,0,0,0,0};
 static readonly byte[] KeyboardQueryPacket={0x43,0x00,0x00,0x02,0xa0,0x01,0xe6};
 public BatteryMonitor(Action<int?,bool> callback) : this(callback,false) {}
 public BatteryMonitor(Action<int?,bool> callback,bool isKeyboard) {
  keyboard=isKeyboard;
  logPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,keyboard?"KeyboardConnection.log":"BatteryConnection.log");
  status=new BatteryStatus((v,c)=> {
   Log(v.HasValue?"Battery="+v.Value+" charging="+c:"Display unknown: device removed or no valid battery for 120s");
   try {callback(v,c);} catch(ObjectDisposedException) {}
  },()=>DateTime.UtcNow);
  worker=new Thread(Run) {IsBackground=true,Name="Mouse battery HID"}; worker.Start();
 }
 public void Refresh() {refresh.Set();}
 public void Dispose() {stop.Set(); refresh.Set(); worker.Join(1500);}
 void Log(string message) {
  try {
   if(File.Exists(logPath) && new FileInfo(logPath).Length>65536) File.WriteAllText(logPath,"");
   File.AppendAllText(logPath,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+message+Environment.NewLine);
  } catch(IOException) {} catch(UnauthorizedAccessException) {}
 }
 void Run() {
  Log(keyboard?"Keyboard monitor started; listening for battery and connection reports":"Monitor started; temporary timeout grace=120s; reopen after 3 missed queries");
  int previousCount=-1;
  while(!stop.WaitOne(0)) {
   var devices=FindDevices();
   if(devices.Count!=previousCount) {Log("Matching HID interfaces="+devices.Count); previousCount=devices.Count;}
   if(keyboard && preferredPath!=null && !KeyboardInterfaceTracker.Contains(devices,preferredPath)) {
    Log("Previous keyboard interface is no longer present; clearing battery");
    status.Unavailable(true); preferredPath=null;
   }
   if(preferredPath!=null && devices.Remove(preferredPath)) devices.Insert(0,preferredPath);
   status.Unavailable(devices.Count==0);
   foreach(string path in devices) {
    if(stop.WaitOne(0)) return;
    if(RunDevice(path,devices)) break;
   }
   if(stop.WaitOne(0)) return;
   status.Unavailable(false);
   if(keyboard && keyboardRescanNow) {keyboardRescanNow=false; continue;}
   if(WaitHandle.WaitAny(new WaitHandle[]{stop,refresh},5000)==0) return;
  }
 }
 bool RunDevice(string path,List<string> initialDevices) {
  if(keyboard) return RunKeyboardDevice(path,initialDevices);
  using(var inputHandle=Native.CreateFile(path,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero))
  using(var outputHandle=Native.CreateFile(path,0x40000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero)) {
   if(inputHandle.IsInvalid||outputHandle.IsInvalid) {Log("HID open failed: "+Marshal.GetLastWin32Error()); return false;}
   bool received=false;
   try {
    using(var input=new FileStream(inputHandle,FileAccess.Read,65,true))
    using(var output=new FileStream(outputHandle,FileAccess.Write,65,true)) {
     Log("HID opened; syncing");
     byte[] buffer=new byte[65]; Task<int> read=input.ReadAsync(buffer,0,buffer.Length);
     bool needsSync=true, waiting=false; int misses=0;
     DateTime nextQuery=DateTime.UtcNow, deadline=DateTime.MaxValue;
     while(!stop.WaitOne(0)) {
      // Consume ready input before evaluating timeouts or sending another query.
      if(read.IsCompleted) {
       int count=read.GetAwaiter().GetResult(); if(count==0) throw new IOException("HID input closed");
       int percent; bool charge;
       if((keyboard?TryParseKeyboard(buffer,count,out percent,out charge):TryParseBattery(buffer,count,out percent,out charge))) {
        if(misses>0) Log("Battery response recovered after "+misses+" missed queries");
        received=true; preferredPath=path; waiting=false; misses=0; status.Accept(percent,charge);
       }
       read.Dispose(); buffer=new byte[65]; read=input.ReadAsync(buffer,0,buffer.Length);
      }
      DateTime current=DateTime.UtcNow;
      status.Unavailable(false);
      if(waiting && current>=deadline) {
       waiting=false; needsSync=true; misses++;
       Log("Query timeout (5s), miss="+misses+"; retaining recent battery");
       if(!received || misses>=3) {Log("Reopening HID after missing responses"); return received;}
       nextQuery=current.AddSeconds(2);
      }
      if(current>=nextQuery) {
       if(needsSync) {Send(output,keyboard?KeyboardSyncPacket:SyncPacket); if(stop.WaitOne(150)) break; needsSync=false;}
       Send(output,keyboard?KeyboardQueryPacket:QueryPacket);
       current=DateTime.UtcNow; nextQuery=current.AddSeconds(30); deadline=current.AddSeconds(5); waiting=true;
      }
      int ms=(int)Math.Max(1,Math.Min(1000,(nextQuery-DateTime.UtcNow).TotalMilliseconds));
      if(waiting) ms=(int)Math.Max(1,Math.Min(ms,(deadline-DateTime.UtcNow).TotalMilliseconds));
      int signaled=WaitHandle.WaitAny(new WaitHandle[]{stop,refresh,((IAsyncResult)read).AsyncWaitHandle},ms);
      if(signaled==0) break;
      if(signaled==1) nextQuery=DateTime.UtcNow;
     }
    }
   } catch(IOException ex) {Log("HID I/O error: "+ex.Message);}
     catch(UnauthorizedAccessException ex) {Log("HID access error: "+ex.Message);}
     catch(ObjectDisposedException) {}
     catch(AggregateException ex) {Log("HID task error: "+ex.GetBaseException().Message);}
   return received;
  }
 }
 // The keyboard reports A0 after sync and sends A4 on supported connection transitions.
 // Keep reading without periodic A0 requests; expire stale readings when reports stop.
 bool RunKeyboardDevice(string path,List<string> initialDevices) {
  using(var inputHandle=Native.CreateFile(path,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero))
  using(var outputHandle=Native.CreateFile(path,0x40000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero)) {
   if(inputHandle.IsInvalid||outputHandle.IsInvalid) {Log("Keyboard HID open failed: "+Marshal.GetLastWin32Error()); return false;}
   bool received=false, synchronized=false;
   try {
    using(var input=new FileStream(inputHandle,FileAccess.Read,65,true))
    using(var output=new FileStream(outputHandle,FileAccess.Write,65,true)) {
     byte[] buffer=new byte[65]; Task<int> read=input.ReadAsync(buffer,0,buffer.Length);
     DateTime nextSync=DateTime.UtcNow;
     var interfaces=new KeyboardInterfaceTracker(path,initialDevices);
     DateTime nextInterfaceScan=DateTime.UtcNow.AddSeconds(2);
     while(!stop.WaitOne(0)) {
      if(read.IsCompleted) {
       int count=read.GetAwaiter().GetResult(); if(count==0) throw new IOException("HID input closed");
       int percent; bool charge,connected; byte channel;
       if(TryParseKeyboard(buffer,count,out percent,out charge)) {
        received=true; synchronized=true; preferredPath=path; status.Accept(percent,charge);
       } else if(TryParseKeyboardConnection(buffer,count,out channel,out connected)) {
        received=true; preferredPath=path;
        if(!connected) {Log("Keyboard connection notification: channel="+channel+" disconnected"); status.Unavailable(true);}
        else {Log("Keyboard connection notification: channel="+channel+" connected; syncing"); synchronized=false; nextSync=DateTime.UtcNow;}
       } else if(IsKeyboardSyncReply(buffer,count)) {
        received=true; synchronized=true; preferredPath=path; Log("Keyboard sync acknowledged; listening for reports");
       }
       read.Dispose(); buffer=new byte[65]; read=input.ReadAsync(buffer,0,buffer.Length);
      }
      status.Unavailable(false);
      if(DateTime.UtcNow>=nextInterfaceScan) {
       nextInterfaceScan=DateTime.UtcNow.AddSeconds(2);
       string nextPath;
       if(interfaces.Update(FindDevices(),out nextPath)) {
        status.Unavailable(true); // The previous interface's battery must not be attributed to another device.
        preferredPath=nextPath; keyboardRescanNow=true;
        Log(nextPath==null?"Keyboard interface removed; re-enumerating":"New keyboard interface detected; switching");
        return true;
       }
      }
      if(!synchronized && DateTime.UtcNow>=nextSync) {
       Send(output,KeyboardSyncPacket); Log("Keyboard sync sent"); nextSync=DateTime.UtcNow.AddSeconds(30);
      }
      int signaled=WaitHandle.WaitAny(new WaitHandle[]{stop,refresh,((IAsyncResult)read).AsyncWaitHandle},1000);
      if(signaled==0) break;
      if(signaled==1) {synchronized=false; nextSync=DateTime.UtcNow;}
     }
    }
   } catch(IOException ex) {
      Log("Keyboard HID I/O error: "+ex.Message);
      if(!KeyboardInterfaceTracker.Contains(FindDevices(),path)) {
       Log("Keyboard interface removed after I/O error; clearing battery");
       status.Unavailable(true); preferredPath=null; keyboardRescanNow=true;
      }
     }
     catch(UnauthorizedAccessException ex) {Log("Keyboard HID access error: "+ex.Message);}
     catch(ObjectDisposedException) {}
     catch(AggregateException ex) {Log("Keyboard HID task error: "+ex.GetBaseException().Message);}
   return received;
  }
 }
 static void Send(FileStream output,byte[] command) {
  byte[] report=new byte[65]; Array.Copy(command,0,report,1,command.Length);
  Task write=output.WriteAsync(report,0,report.Length);
  if(!write.Wait(1000)) throw new IOException("HID output timed out");
  write.GetAwaiter().GetResult();
 }
 internal static bool TryParseBattery(byte[] data,int count,out int percent,out bool charging) {
  percent=0; charging=false;
  if(data==null||count<10||count>data.Length||data[0]!=0||data[1]!=0x5c||data[2]!=5||data[3]!=0x80||data[5]!=0||data[6]!=0xb7||data[7]>100||data[9]!=0xff) return false;
  if((byte)(0x35+data[1]+data[2]+data[3]+data[9])!=data[4]) return false;
  percent=data[7]; charging=data[8]!=0; return true;
 }
 internal static bool TryParseKeyboard(byte[] data,int count,out int percent,out bool charging) {
  percent=0; charging=false;
  // Windows adds report ID 0 before the 64-byte USB packet.
  if(data==null||count<11||count>data.Length||data[0]!=0||data[1]!=0x43||data[2]!=3||data[3]!=0||data[4]!=0x02||data[5]!=0xa0||(data[6]&0x0f)!=1||data[8]>100||data[9]>1) return false;
  int checksum=0; for(int i=1;i<=10;i++) if(i!=7) checksum+=data[i];
  if((byte)checksum!=data[7]) return false;
  percent=data[8]; charging=data[9]!=0; return true;
 }
 internal static bool TryParseKeyboardConnection(byte[] data,int count,out byte channel,out bool connected) {
  channel=0; connected=false;
  if(!ValidKeyboardFrame(data,count,0x02,0xa4,2) || data[9]>1) return false;
  channel=data[8]; connected=data[9]!=0; return true;
 }
 internal static bool IsKeyboardSyncReply(byte[] data,int count) {
  if(data==null || count<8 || data[2]<5) return false;
  return ValidKeyboardFrame(data,count,0x01,0x00,data[2]);
 }
 static bool ValidKeyboardFrame(byte[] data,int count,byte command,byte subcommand,int length) {
  if(data==null||count<8+length||count>data.Length||length>57||data[0]!=0||data[1]!=0x43||data[2]!=length||data[3]!=0||data[4]!=command||data[5]!=subcommand||(data[6]&0x0f)!=1) return false;
  int checksum=0; for(int i=1;i<8+length;i++) if(i!=7) checksum+=data[i];
  return (byte)checksum==data[7];
 }
 List<string> FindDevices() {
  var paths=new List<string>(); Guid g; Native.HidD_GetHidGuid(out g);
  IntPtr set=Native.SetupDiGetClassDevs(ref g,IntPtr.Zero,IntPtr.Zero,0x12); if(set==new IntPtr(-1)) return paths;
  try {
   for(uint i=0;;i++) {
    var d=new Native.InterfaceData(); d.cbSize=Marshal.SizeOf(typeof(Native.InterfaceData));
    if(!Native.SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref g,i,ref d)) break;
    uint n; Native.SetupDiGetDeviceInterfaceDetail(set,ref d,IntPtr.Zero,0,out n,IntPtr.Zero); if(n<8) continue;
    IntPtr detail=Marshal.AllocHGlobal((int)n);
    try {
     Marshal.WriteInt32(detail,IntPtr.Size==8?8:4+Marshal.SystemDefaultCharSize);
     if(!Native.SetupDiGetDeviceInterfaceDetail(set,ref d,detail,n,out n,IntPtr.Zero)) continue;
     string path=Marshal.PtrToStringAuto(IntPtr.Add(detail,4));
     if(path==null||path.IndexOf("vid_276d",StringComparison.OrdinalIgnoreCase)<0) continue;
     using(var h=Native.CreateFile(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
      if(h.IsInvalid) continue; IntPtr prep; if(!Native.HidD_GetPreparsedData(h,out prep)) continue;
      Native.Caps caps; int result; try {result=Native.HidP_GetCaps(prep,out caps);} finally {Native.HidD_FreePreparsedData(prep);}
      if(result>=0&&caps.UsagePage==(keyboard?0xff01:0xffa0)&&caps.Usage==1&&caps.InputReportByteLength==65&&caps.OutputReportByteLength==65) paths.Add(path);
     }
    } finally {Marshal.FreeHGlobal(detail);}
   }
  } finally {Native.SetupDiDestroyDeviceInfoList(set);}
  return paths;
 }
}
