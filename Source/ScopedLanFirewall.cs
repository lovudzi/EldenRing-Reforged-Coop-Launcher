using System.Net;
using System.Runtime.InteropServices;
namespace EldenRingLauncher;

internal sealed class ScopedLanFirewall : IDisposable
{
    private static readonly string Group="EldenRingLauncher Scoped LAN";
    private readonly string prefix="EldenRingLauncher LAN "+Environment.ProcessId+"-"+Guid.NewGuid().ToString("N");
    private readonly List<string> installed=[];
    private object? store;
    internal string? Warning {get;private set;}
    internal static ScopedLanFirewall Open(string application,IPAddress local,IPAddress peer,params (int Protocol,int Port)[] entries)
        =>OpenRules(application,local,peer.ToString(),WifiLanProbe.Private(peer)&&!local.Equals(peer),entries);
    internal static ScopedLanFirewall OpenSync(string application,WifiV4 link) {
        uint address=WifiLanProbe.UInt(link.Address);
        int prefix=link.Prefix;
        uint net=prefix is >=16 and <=31?address&(uint.MaxValue<<(32-prefix)):0;
        var cidr=new IPAddress(new[]{(byte)(net>>24),(byte)(net>>16),(byte)(net>>8),(byte)net})+"/"+prefix;
        return OpenRules(application,link.Address,cidr,net!=0,[(6,LanCoopProof.Port)]);
    }
    private static ScopedLanFirewall OpenRules(string application,IPAddress local,string remote,bool remoteOk,(int Protocol,int Port)[] entries) {
        var lease=new ScopedLanFirewall();
        if(!OperatingSystem.IsWindows())return lease;
        try {
            if(!WifiLanProbe.Private(local)||!remoteOk||entries.Length==0)
                throw new ArgumentException("Неверные границы правила LAN.");
            Disk.Check(application);
            var p=Type.GetTypeFromProgID("HNetCfg.FwPolicy2")??throw new InvalidOperationException();
            var r=Type.GetTypeFromProgID("HNetCfg.FWRule")??throw new InvalidOperationException();
            dynamic policy=Activator.CreateInstance(p)!; dynamic rules=policy.Rules;
            lease.store=rules;
            foreach(var (protocol,port) in entries.Distinct()) {
                if(protocol is not (6 or 17)||port is <47584 or >47597)
                    throw new ArgumentException("Недопустимый порт правила LAN.");
                dynamic rule=Activator.CreateInstance(r)!;
                string name=lease.prefix+"-"+protocol+"-"+port;
                rule.Name=name;rule.Grouping=Group;rule.ApplicationName=application;
                rule.Protocol=protocol;rule.LocalPorts=port.ToString(System.Globalization.CultureInfo.InvariantCulture);
                rule.LocalAddresses=local.ToString();rule.RemoteAddresses=remote;
                rule.Profiles=7;rule.Direction=1;rule.Action=1;rule.EdgeTraversal=false;rule.Enabled=true;
                rules.Add(rule);lease.installed.Add(name);
            }
        }catch(Exception e) when(e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or
            IOException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) {
            lease.Dispose();
            lease.Warning="Брандмауэр Windows не принял правило LAN. Локальная политика или права администратора могут его блокировать.";
        }
        return lease;
    }
    public void Dispose() {
        if(store is null)return;
        foreach(string rule in installed)try{((dynamic)store).Remove(rule);}
            catch(Exception e) when(e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
        installed.Clear();store=null;
    }
}
