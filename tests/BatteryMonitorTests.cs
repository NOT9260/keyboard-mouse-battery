using System;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;
class BatteryMonitorTests {
 static void Assert(bool value,string label) {if(!value) throw new Exception(label);}
 static void CheckStatus() {
  var t=new DateTime(2026,11,11,0,0,0,DateTimeKind.Utc);
  var changes=new List<string>();
  var status=new BatteryStatus((p,c)=>changes.Add((p.HasValue?p.ToString():"unknown")+":"+c),()=>t);
  status.Accept(74,false);
  t=t.AddSeconds(5); status.Unavailable(false);
  Assert(changes.Count==1,"5s timeout erased valid battery");
  t=t.AddSeconds(110); status.Unavailable(false);
  Assert(changes.Count==1,"temporary silence erased battery too soon");
  status.Accept(74,false); // An identical unsolicited report must renew freshness.
  t=t.AddSeconds(119); status.Unavailable(false);
  Assert(changes.Count==1,"same-value report did not renew freshness");
  t=t.AddSeconds(1); status.Unavailable(false);
  Assert(changes.Count==2 && changes[1]=="unknown:False","120s stale data was retained");
  status.Accept(74,true);
  Assert(changes[2]=="74:True","recovery did not restore charging state");
  status.Unavailable(true);
  Assert(changes[3]=="unknown:False","removed device kept old battery");
  Console.WriteLine("PASS: temporary timeout, freshness renewal, expiry, recovery, removal");
 }
 static void CheckParser() {
  int p; bool c; byte[] frame={0,0x5c,5,0x80,0x15,0,0xb7,74,1,0xff};
  Assert(BatteryMonitor.TryParseBattery(frame,frame.Length,out p,out c)&&p==74&&c,"valid battery rejected");
  frame[4]++; Assert(!BatteryMonitor.TryParseBattery(frame,frame.Length,out p,out c),"bad checksum accepted");
  frame[4]--; frame[7]=101; Assert(!BatteryMonitor.TryParseBattery(frame,frame.Length,out p,out c),"invalid level accepted");
  frame[7]=74; Assert(!BatteryMonitor.TryParseBattery(frame,8,out p,out c),"short frame accepted");
  frame[6]=0xa1; Assert(!BatteryMonitor.TryParseBattery(frame,frame.Length,out p,out c),"other response accepted");
  Console.WriteLine("PASS: valid reply, checksum, range, short frame, other command");
 }
 static void CheckKeyboardParser() {
  int p; bool c; byte[] frame={0,0x43,3,0,2,0xa0,0x51,0x8b,74,0,8};
  Assert(BatteryMonitor.TryParseKeyboard(frame,frame.Length,out p,out c)&&p==74&&!c,"observed keyboard frame rejected");
  frame[9]=1; frame[7]++; Assert(BatteryMonitor.TryParseKeyboard(frame,frame.Length,out p,out c)&&c,"keyboard charging status rejected");
  frame[7]++; Assert(!BatteryMonitor.TryParseKeyboard(frame,frame.Length,out p,out c),"keyboard bad checksum accepted");
  frame[7]--; frame[6]=0x52; frame[7]++; Assert(!BatteryMonitor.TryParseKeyboard(frame,frame.Length,out p,out c),"non-keyboard device accepted");
  frame[6]=0x51; frame[7]--; frame[8]=101; Assert(!BatteryMonitor.TryParseKeyboard(frame,frame.Length,out p,out c),"keyboard invalid level accepted");
  frame[8]=74; Assert(!BatteryMonitor.TryParseKeyboard(frame,10,out p,out c),"keyboard truncated response accepted");
  Console.WriteLine("PASS: keyboard frame, charge, checksum, device type, level and length");
 }
 static void CheckKeyboardConnection() {
  byte ch; bool connected;
  byte[] f={0,0x43,2,0,2,0xa4,0x11,0x04,8,0};
  Assert(BatteryMonitor.TryParseKeyboardConnection(f,f.Length,out ch,out connected)&&ch==8&&!connected,"keyboard disconnect rejected");
  f[9]=1; f[7]++; Assert(BatteryMonitor.TryParseKeyboardConnection(f,f.Length,out ch,out connected)&&connected,"keyboard reconnect rejected");
  f[7]++; Assert(!BatteryMonitor.TryParseKeyboardConnection(f,f.Length,out ch,out connected),"bad connection checksum accepted");
  byte[] sync={0,0x43,5,0,1,0,0x11,0x5e,4,0,0,0,0};
  Assert(BatteryMonitor.IsKeyboardSyncReply(sync,sync.Length),"sync response rejected");
  sync[7]++; Assert(!BatteryMonitor.IsKeyboardSyncReply(sync,sync.Length),"bad sync checksum accepted");
  Console.WriteLine("PASS: keyboard disconnect, reconnect, sync and checksums");
 }
 static void CheckKeyboardInterfaces() {
  string preferred; var tracker=new KeyboardInterfaceTracker("receiver",new[]{"receiver"});
  Assert(!tracker.Update(new[]{"RECEIVER"},out preferred),"case-only difference triggered switch");
  Assert(tracker.Update(new[]{"receiver","wired"},out preferred)&&preferred=="wired","wired insertion was not selected");
  tracker=new KeyboardInterfaceTracker("wired",new[]{"receiver","wired"});
  Assert(!tracker.Update(new[]{"wired","receiver"},out preferred),"stable interfaces triggered switch");
  Assert(tracker.Update(new[]{"receiver"},out preferred)&&preferred==null,"wired removal was not detected");
  Assert(KeyboardInterfaceTracker.Contains(new[]{"receiver","WIRED"},"wired"),"present interface was not matched case-insensitively");
  Assert(!KeyboardInterfaceTracker.Contains(new[]{"receiver"},"wired"),"removed wired interface was reported present");
  Console.WriteLine("PASS: keyboard USB insertion, stable interface and removal");
 }
 static void CheckDisconnectedReceiver() {
  var t=new DateTime(2026,11,20,9,41,0,DateTimeKind.Utc);
  var seen=new List<string>();
  var status=new BatteryStatus((p,c)=>seen.Add(p.HasValue?p.Value.ToString():"unknown"),()=>t);
  status.Accept(99,false);
  t=t.AddSeconds(119); status.Unavailable(false);
  Assert(seen.Count==1,"keyboard reading expired too soon");
  t=t.AddSeconds(1); status.Unavailable(false);
  Assert(seen.Count==2&&seen[1]=="unknown","receiver remained connected without fresh keyboard reports");
  status.Accept(55,true); status.Unavailable(true);
  Assert(seen.Count==4&&seen[3]=="unknown","old battery survived interface switch or disconnect");
  Console.WriteLine("PASS: disconnected keyboard with receiver present and interface switch");
 }
 static void Main(string[] args) {
  Assert(Marshal.SizeOf(typeof(Native.Caps))==64,"HIDP_CAPS must be 64 bytes");
  Assert(Marshal.OffsetOf(typeof(Native.Caps),"NumberLinkCollectionNodes").ToInt32()==44,"HIDP_CAPS field offset incorrect");
  Assert(Marshal.OffsetOf(typeof(Native.Caps),"NumberFeatureDataIndices").ToInt32()==62,"HIDP_CAPS final field offset incorrect");
  Console.WriteLine("PASS: native HIDP_CAPS size and offsets");
  CheckStatus(); CheckParser(); CheckKeyboardParser(); CheckKeyboardConnection(); CheckKeyboardInterfaces(); CheckDisconnectedReceiver();
  if(args.Length==0) return;
  int reports=0,unknown=0;
  using(var monitor=new BatteryMonitor((p,c)=> {
   Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff")+" STATUS="+(p.HasValue?p.ToString():"unknown")+" CHARGE="+c);
   if(p.HasValue) Interlocked.Increment(ref reports); else Interlocked.Increment(ref unknown);
  })) {Thread.Sleep(52000);}
  Assert(reports>0,"live mouse returned no battery");
  Assert(unknown==0,"live battery went unknown during grace period");
  Console.WriteLine("PASS: 52s live monitoring, no premature gray");
 }
}
