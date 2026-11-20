using System; using System.Threading;
class DualMonitorTests {
 static void Main(){int mouse=-1,keyboard=-1; bool mc=false,kc=false;
 using(var m=new BatteryMonitor((p,c)=>{if(p.HasValue){mouse=p.Value;mc=c;Console.WriteLine("MOUSE="+mouse+" CHARGE="+c);}}))
 using(var k=new BatteryMonitor((p,c)=>{if(p.HasValue){keyboard=p.Value;kc=c;Console.WriteLine("KEYBOARD="+keyboard+" CHARGE="+c);}},true)) {Thread.Sleep(15000);}
 Console.WriteLine("RESULT MOUSE="+mouse+" KEYBOARD="+keyboard+" MOUSE_CHARGE="+mc+" KEYBOARD_CHARGE="+kc);
 if(keyboard<0)Environment.ExitCode=2;
 }
}
