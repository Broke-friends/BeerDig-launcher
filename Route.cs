using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace BigDig {
// A VPN on the administrator's computer takes the whole traffic. Its servers hide the computer from direct
// connections, so every player ends up behind a slow relay. The builds leave through the home adapter instead.
// Nothing is changed in Windows or in the VPN: the sockets of the engine are bound to the address of that adapter.
sealed partial class Station {
    public bool Bypass=true;
    public string Vpn { get; internal set; }=""; // the adapter that the builds go around now
    internal IPAddress Forced; // for the network test
    IPAddress way;
    Detour detour;
    internal int Detoured=>detour?.Opened??0;
    // True when the way out has changed and a running engine has to start again.
    bool ChooseWay(){
        string vpn="";
        var home=!Bypass?null:Forced??(Host&&!Local?Route.Home(out vpn):null);
        // The home adapter also works after the VPN is switched off. Do not drop the players because of that.
        bool keep=home==null&&way!=null&&Bypass&&Running&&Route.Has(way);
        Vpn=home==null?"":vpn;
        if(keep||Equals(home,way))return false;
        way=home;return true;
    }
    void OpenDetour(){
        detour?.Dispose();detour=null;
        if(way!=null)detour=new Detour(way);
    }
    public void SetBypass(bool enable){
        if(Bypass==enable)return;
        Bypass=enable;Save();
        if(Running&&ChooseWay()){Stop();Start();}
    }
    // The VPN was switched on or off, or the home network gave another address.
    bool Reroute(){
        long changed=Interlocked.Read(ref addressChanged);
        if(changed==0||DateTime.UtcNow.Ticks-changed<TimeSpan.TicksPerSecond*4)return false;
        if(Interlocked.CompareExchange(ref addressChanged,0,changed)!=changed||!ChooseWay())return false;
        Stop();Start();
        return true;
    }
}
static class Route {
    [DllImport("iphlpapi.dll")]static extern int GetBestInterface(uint address,out int index);
    // The address of the real network card if Windows sends the traffic to a virtual adapter now. Otherwise null.
    // Without an answer from Windows the builds simply leave in the usual way.
    public static IPAddress Home(out string vpn){
        try{return Find(out vpn);}catch(Exception e) when(Unknown(e)){vpn="";return null;}
    }
    static bool Unknown(Exception e)=>e is NetworkInformationException||e is System.Security.SecurityException||e is UnauthorizedAccessException||e is IOException;
    static IPAddress Find(out string vpn){
        vpn="";
        if(GetBestInterface(BitConverter.ToUInt32(new byte[]{1,1,1,1},0),out int best)!=0)return null;
        IPAddress home=null;
        foreach(var card in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up).OrderByDescending(n=>n.Speed)){
            IPInterfaceProperties about;int index;
            try{about=card.GetIPProperties();index=about.GetIPv4Properties()?.Index??-1;}catch(NetworkInformationException){continue;}
            bool real=Real(card);
            if(index==best){if(real)return null;vpn=card.Name;}
            else if(real&&home==null&&about.GatewayAddresses.Any(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&!a.Address.Equals(IPAddress.Any)))
                home=about.UnicastAddresses.Select(a=>a.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork);
        }
        if(home==null||vpn==""){vpn="";return null;}
        return home;
    }
    public static bool Has(IPAddress address){
        try{return NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up&&n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(address)));}
        catch(Exception e) when(Unknown(e)){return false;}
    }
    // The type and the speed of an adapter are whatever its driver says. The bus tells a card from a program.
    static bool Real(NetworkInterface card){
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\"+card.Id+@"\Connection")){
            string device=key?.GetValue("PnpInstanceID") as string??"";
            return device.StartsWith("PCI\\",StringComparison.OrdinalIgnoreCase)||device.StartsWith("USB\\",StringComparison.OrdinalIgnoreCase);
        }
    }
}
// Syncthing cannot choose an adapter for relays and for the search of players, but it can use a proxy.
// This one lives inside the launcher, serves only its own engine and opens every connection from the given address.
// If that fails, the engine itself connects in the usual way.
sealed class Detour:IDisposable {
    const string User="bigdig";
    readonly string word=Guid.NewGuid().ToString("N"); // other programs on this computer must not use it
    readonly IPAddress way;
    readonly TcpListener door=new TcpListener(IPAddress.Loopback,0);
    volatile bool closed;
    int opened;
    public int Opened=>opened;
    public string Address=>"socks5://"+User+":"+word+"@"+door.LocalEndpoint;
    public Detour(IPAddress from){way=from;door.Start();_=Listen();}
    public void Dispose(){closed=true;door.Stop();}
    async Task Listen(){
        while(!closed){
            try{_=Serve(await door.AcceptTcpClientAsync().ConfigureAwait(false));}
            catch(Exception e) when(e is SocketException||e is ObjectDisposedException||e is InvalidOperationException){
                if(!closed)await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }
    async Task Serve(TcpClient client){
        using(client){
            try{
                client.NoDelay=true;
                var near=client.GetStream();
                async Task<byte[]> take(int count){
                    var data=new byte[count];
                    for(int at=0,n;at<count;at+=n)if((n=await near.ReadAsync(data,at,count-at).ConfigureAwait(false))==0)throw new EndOfStreamException();
                    return data;
                }
                Task say(params byte[] data)=>near.WriteAsync(data,0,data.Length);
                Task answer(byte code)=>say(5,code,0,1,0,0,0,0,0,0);
                var head=await take(2).ConfigureAwait(false);
                if(head[0]!=5)return;
                if(!(await take(head[1]).ConfigureAwait(false)).Contains((byte)2)){await say(5,255).ConfigureAwait(false);return;}
                await say(5,2).ConfigureAwait(false);
                head=await take(2).ConfigureAwait(false);
                string user=Encoding.ASCII.GetString(await take(head[1]).ConfigureAwait(false));
                string pass=Encoding.ASCII.GetString(await take((await take(1).ConfigureAwait(false))[0]).ConfigureAwait(false));
                bool own=user==User&&pass==word;
                await say(1,(byte)(own?0:1)).ConfigureAwait(false);
                if(!own)return;
                head=await take(4).ConfigureAwait(false);
                byte[] place=await take(head[3]==1?4:head[3]==4?16:(await take(1).ConfigureAwait(false))[0]).ConfigureAwait(false);
                var end=await take(2).ConfigureAwait(false);
                if(head[1]!=1||head[3]!=1&&head[3]!=3){await answer((byte)(head[1]!=1?7:8)).ConfigureAwait(false);return;}
                TcpClient far=null;
                try{
                    try{
                        var address=head[3]==1?new IPAddress(place):(await Dns.GetHostAddressesAsync(Encoding.ASCII.GetString(place)).ConfigureAwait(false)).First(a=>a.AddressFamily==AddressFamily.InterNetwork);
                        far=new TcpClient(new IPEndPoint(way,0));
                        await far.ConnectAsync(address,end[0]<<8|end[1]).ConfigureAwait(false);
                    }catch(Exception e) when(e is SocketException||e is InvalidOperationException){await answer(4).ConfigureAwait(false);return;}
                    far.NoDelay=true;
                    // The engine watches only its half of the way. Notice here that the other side is gone.
                    far.Client.IOControl(IOControlCode.KeepAliveValues,new[]{1,60000,10000}.SelectMany(BitConverter.GetBytes).ToArray(),null);
                    Interlocked.Increment(ref opened);
                    await answer(0).ConfigureAwait(false);
                    var there=far.GetStream();
                    await Task.WhenAny(near.CopyToAsync(there),there.CopyToAsync(near)).ConfigureAwait(false);
                }finally{far?.Close();}
            }catch(Exception e) when(e is IOException||e is SocketException||e is ObjectDisposedException||e is InvalidOperationException){} // the connection is over
        }
    }
}
}
