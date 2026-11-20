using System;using System.Reflection;using System.Collections;using System.Threading;
class HidStress {
 static void Main(){int callbacks=0; using(var mouse=new BatteryMonitor((p,c)=>{if(p.HasValue){Console.WriteLine("MOUSE="+p);Interlocked.Increment(ref callbacks);}})) using(var keyboard=new BatteryMonitor((p,c)=>{if(p.HasValue){Console.WriteLine("KEYBOARD="+p);Interlocked.Increment(ref callbacks);}},true)) {var method=typeof(BatteryMonitor).GetMethod("FindDevices",BindingFlags.NonPublic|BindingFlags.Instance); for(int i=0;i<300;i++){method.Invoke(mouse,null);method.Invoke(keyboard,null);if(i%20==0){GC.Collect();GC.WaitForPendingFinalizers();}} Thread.Sleep(11000); Console.WriteLine("PASS: 600 HID enumerations, forced garbage collection, callbacks="+callbacks);}}
}
