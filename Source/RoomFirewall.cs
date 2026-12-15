using System.Runtime.InteropServices;
using System.Net;
using System.Net.NetworkInformation;
namespace EldenRingLauncher;

internal sealed class RoomFirewall : IDisposable {
    private const string Group="EldenRingLauncher EasyTier room chat";
    private readonly string name;
    private object? rules;
    private readonly HashSet<string>? before=CaptureAdapters();
    private IPAddress? installed;
    private static HashSet<string>? CaptureAdapters() {
        try{return NetworkInterface.GetAllNetworkInterfaces().Select(n=>n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);}
        catch(NetworkInformationException){return null;}
    }
    private IPAddress? OwnedAddress(string adapter) {
        if(before is null)return null;
        var matches=NetworkInterface.GetAllNetworkInterfaces().Where(n=>
            n.Name.Equals(adapter,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1||before.Contains(matches[0].Id)||matches[0].OperationalStatus!=OperationalStatus.Up)
            return null;
        var addresses=matches[0].GetIPProperties().UnicastAddresses.Select(u=>u.Address).Where(PeerJson.Inside).Distinct().ToArray();
        return addresses.Length==1?addresses[0]:null;
    }
    private DateTime retryAfter;
    internal RoomFirewall(Guid id)=>name="EldenRingLauncher EasyTier chat "+id.ToString("N");
    internal void Update(string adapter) {
        if(!OperatingSystem.IsWindows()||DateTime.UtcNow<retryAfter)return;
        retryAfter=DateTime.UtcNow.AddSeconds(3);
        try {
            var local=OwnedAddress(adapter);
            if(installed!=null&&installed.Equals(local))return;
            if(installed!=null){((dynamic)rules!).Remove(name);installed=null;rules=null;}
            if(local is null)return;
            string exe=Environment.ProcessPath??throw new InvalidOperationException();
            var policyType=Type.GetTypeFromProgID("HNetCfg.FwPolicy2")??throw new InvalidOperationException();
            var ruleType=Type.GetTypeFromProgID("HNetCfg.FWRule")??throw new InvalidOperationException();
            dynamic policy=Activator.CreateInstance(policyType)!;
            dynamic firewall=policy.Rules;
            // Group is ours; only remove stale entries for the exact same executable.
            var stale=new List<string>();
            foreach(dynamic existing in firewall)
                if(Equals((string)existing.Grouping,Group)&&SignatureIndex.Eq((string)existing.ApplicationName,exe))
                    stale.Add((string)existing.Name);
            foreach(string item in stale)firewall.Remove(item);
            dynamic rule=Activator.CreateInstance(ruleType)!;
            rule.Name=name;rule.Grouping=Group;rule.ApplicationName=exe;
            rule.Protocol=17;rule.LocalPorts=RoomChat.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            rule.RemotePorts=rule.LocalPorts;
            rule.LocalAddresses=local.ToString();
            byte[] ip=local.GetAddressBytes();
            rule.RemoteAddresses=$"{ip[0]}.{ip[1]}.{ip[2]}.0/24";
            rule.Interfaces=new object[]{adapter};
            rule.Profiles=7;rule.Direction=1;rule.Action=1;rule.EdgeTraversal=false;rule.Enabled=true;
            firewall.Add(rule);rules=firewall;installed=local;
        }catch(Exception e) when(e is COMException or InvalidOperationException or UnauthorizedAccessException or System.Net.NetworkInformation.NetworkInformationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) {
            // Managed PCs can prohibit local rules. Do not change their policy or disable the firewall.
        }
    }
    public void Dispose() {
        if(rules is null)return;
        try{((dynamic)rules).Remove(name);}catch(COMException){}catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
    }
}
