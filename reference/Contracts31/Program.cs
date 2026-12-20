using Ignite.Reference.Contracts31;
static void Assert(bool ok, string name)
{
    if(!ok) throw new InvalidOperationException("FAIL: "+name);
    Console.WriteLine("PASS: "+name);
}
Assert(Contracts.Driver(new(true,true,true,28))==DriverState.MissingDriver,"missing 28");
Assert(Contracts.Driver(new(true,true,true,1))==DriverState.NotConfigured,"not configured 1");
Assert(Contracts.Driver(new(true,true,true,22))==DriverState.DeviceProblem,"disabled is problem, not missing");
Assert(Contracts.Driver(new(true,false,true,28))==DriverState.Unknown,"invalid status");
Assert(Contracts.Driver(new(false,true,true,28))==DriverState.NotPresent,"disconnected");
Assert(Contracts.Driver(new(true,true,false,28))==DriverState.NoProblemReported,"problem flag required");
var a=new ProcessPoint[]{new(1,100,10),new(2,100,10),new(3,100,10)};
var b=new ProcessPoint[]{new(1,100,12),new(2,100,10),new(3,101,12),new(4,null,null)};
Assert(Contracts.ProcessWindow(a,b)==new ProcessCounts(4,1,1,2),"process window and PID reuse");
var rows=new Candidate[]{new("ok",true,false,true),new("protected",true,true,true),new("excluded",true,false,true),new("otherScope",true,false,false),new("unknown",false,false,true)};
string[] expectedOk = ["ok"];
Assert(Contracts.SelectAllEligible(rows,new HashSet<string>{"excluded"}).SequenceEqual(expectedOk),"selection exclusions");
Assert(Contracts.Removal(true,false,true,true)==RemovalState.Protected,"protected component wins");
Assert(Contracts.Removal(false,false,false,true)==RemovalState.ModifyOnly,"modify only");
Assert(Contracts.Removal(false,false,true,false)==RemovalState.Removable,"official removable");
var cap=new PowerCapability(true,true,true,true,true,true,true,true,true);
var preview=Contracts.MaximumAcPreview(cap);
Assert(preview is not null && preview.Count==3 && preview["PERFEPP"]==0 && !preview.ContainsKey("CPMINCORES"),"maximum AC preview and no parking");
Assert(Contracts.MaximumAcPreview(cap with {AcMains=false}) is null,"battery blocks");
Assert(Contracts.MaximumAcPreview(cap with {KnownLimits=false}) is null,"unknown limits block");
Assert(Contracts.MaximumAcPreview(cap with {NoConflict=false}) is null,"conflict blocks");
if(args.Contains("--observe-processes",StringComparer.Ordinal))
{
    var first=Contracts.CaptureProcesses();
    Thread.Sleep(1000);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(Contracts.ProcessWindow(first,Contracts.CaptureProcesses())));
}
Console.WriteLine("Reference tests only; not a Windows app or hardware/driver test.");
