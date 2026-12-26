using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace BigDig {
// People with the same rules. The first group is the team itself: every branch and no end.
sealed class Group {
    public string Key="",Name="";
    public DateTime Until=DateTime.MaxValue; // UTC, the first moment without access
    public int Days=3; // the game starts for so long without any news from the administrator
    public string[] Branches={""};
    public bool Team=>Key=="";
}
// A key for one person. It is used up by the first computer that shows it.
sealed class Ticket {
    public string Secret="",Group="",Note="",Peer="",Old=""; // Old: the computer that the new one replaces
    public int Number;
    public DateTime Used;
    public bool Free=>Peer=="";
}
sealed class Seat {
    public string Group="",Was="",Proof="";
    public DateTime? Until; // instead of the date of the group
    public long Stamp; // the last request for another name
    public bool Auto,Refused,Wrong;
    public Seat Copy()=>(Seat)MemberwiseClone();
}
sealed partial class Station {
    const string Boss="Администратор",PassFile="pass.xml";
    // Replaced as a whole on every change, because the window reads them at the same time.
    public volatile Group[] Groups={new Group()};
    public volatile Ticket[] Tickets=new Ticket[0];
    volatile Dictionary<string,Seat> seats=new Dictionary<string,Seat>();
    internal Func<DateTime> Clock=()=>DateTime.UtcNow; // the tests move the time

    public Seat SeatOf(string id)=>seats.TryGetValue(id,out var seat)?seat:new Seat();
    // Damaged settings must not open anything, so an unknown group has no rights.
    public Group GroupOf(string id){string key=SeatOf(id).Group;return Groups.FirstOrDefault(g=>g.Key==key)??new Group{Key="?",Until=DateTime.MinValue,Branches=new string[0]};}
    public DateTime UntilOf(string id)=>SeatOf(id).Until??GroupOf(id).Until;
    public bool Ended(string id)=>Clock()>=UntilOf(id);
    bool Allowed(string id,Branch b)=>GroupOf(id) is Group g&&(g.Team||g.Branches.Contains(b.Key));
    bool Served(string id,Branch b)=>Allowed(id,b)&&!Ended(id);
    static Dictionary<string,T> With<T>(Dictionary<string,T> old,string key,T value)=>new Dictionary<string,T>(old){[key]=value};
    static Dictionary<string,T> Without<T>(Dictionary<string,T> old,string key){var copy=new Dictionary<string,T>(old);copy.Remove(key);return copy;}

    // ---- Names
    static string CleanName(string text){
        text=(text??"").Trim();
        if(text.Length<1||text.Length>32||text.Any(c=>char.IsControl(c)||CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.Format))return null;
        try{return XmlConvert.VerifyXmlChars(text);}catch(XmlException){return null;}
    }
    public static string Called(string name)=>name==Boss?L(Boss,"Administrator"):name;
    static string RequireName(string text)=>CleanName(text)??throw new IOException(L("Введи имя длиной от 1 до 32 символов.","Enter a name of 1 to 32 characters."));
    bool Taken(string name,string id)=>new[]{Boss,"Administrator",id==Id?"":Nick}.Concat(Peers.Where(p=>p.Key!=id).Select(p=>p.Value)).Contains(name,StringComparer.OrdinalIgnoreCase);
    public string Nick { get; private set; }=""; // the administrator's own name
    string wish="";long stamp,handled=-1;
    public bool NameRefused { get; private set; }
    public bool NameWaits=>!Host&&stamp!=0&&stamp!=handled;
    public bool Naming=>Host||Name==null||handled>=0; // an administrator with an older launcher does not read the requests
    public string Shown=>NameWaits?wish:Name;
    // Everybody chooses their own name. The administrator's launcher accepts it if nobody else has it.
    public void Rename(string text){
        string name=RequireName(text);
        if(Host){
            if(name.Equals(Boss,StringComparison.OrdinalIgnoreCase)||name.Equals("Administrator",StringComparison.OrdinalIgnoreCase))name="";
            else if(Taken(name,Id))throw new IOException(L("Это имя уже занято","This name is already taken"));
            Nick=name;Name=name==""?Boss:name;Save();Survey(null);WriteProfiles();return;
        }
        if(name==Shown)return;
        wish=name;stamp=Clock().Ticks;NameRefused=false;Save();Inspect();
    }

    // ---- Keys
    const string Letters="ABCDEFGHIJKLMNOPQRSTUVWXYZ234567",Prefix="BIGDIG";
    static string Encode(byte[] data){
        var text=new StringBuilder();int bits=0,left=0;
        foreach(byte b in data){bits=bits<<8|b;for(left+=8;left>=5;left-=5)text.Append(Letters[bits>>left-5&31]);bits&=255;}
        if(left>0)text.Append(Letters[bits<<5-left&31]);
        return text.ToString();
    }
    static byte[] Decode(string text){
        var data=new List<byte>();int bits=0,left=0;
        foreach(char c in text){bits=(bits<<5|Letters.IndexOf(c))&4095;left+=5;if(left>=8){left-=8;data.Add((byte)(bits>>left));}}
        return data.ToArray();
    }
    static byte[] Bytes(string hex)=>Enumerable.Range(0,hex.Length/2).Select(i=>Convert.ToByte(hex.Substring(2*i,2),16)).ToArray();
    static char Digit(string part){
        int sum=0;
        for(int i=0;i<13;i++){int n=Letters.IndexOf(part[i])*(1+i%2);sum+=n/32+n%32;}
        return Letters[(32-sum%32)%32];
    }
    // The key contains everything that a new launcher needs: the ID of the administrator, the fingerprint of the
    // signature, the secret of this key and a checksum against mistakes in copying.
    public string Code(Ticket t){
        string raw=Id.Replace("-","");
        var body=new byte[]{1}.Concat(Decode(string.Concat(Enumerable.Range(0,4).Select(i=>raw.Substring(14*i,13)))).Take(32)).Concat(Bytes(Pin)).Concat(Bytes(t.Secret)).ToArray();
        return Prefix+Encode(body.Concat(Bytes(Hash(body)).Take(3)).ToArray());
    }
    internal string Stranger(int number)=>IdOf(Bytes(Hash(Encoding.UTF8.GetBytes(Id+number)))); // for the crowd test
    static string IdOf(byte[] digest){
        string raw=Encode(digest);
        raw=string.Concat(Enumerable.Range(0,4).Select(i=>raw.Substring(13*i,13)+Digit(raw.Substring(13*i,13))));
        return string.Join("-",Enumerable.Range(0,8).Select(i=>raw.Substring(7*i,7)));
    }
    // Finds a key inside any text, for example in a whole letter.
    static bool ReadCode(string text,out string id,out string pin,out string secret){
        id=pin=secret="";
        foreach(Match m in Regex.Matches(Regex.Replace((text??"").ToUpperInvariant(),"[^A-Z0-9]",""),Prefix+"(?=([A-Z2-7]{125}))")){
            var data=Decode(m.Groups[1].Value);var body=data.Take(75).ToArray();
            if(body[0]!=1||!data.Skip(75).SequenceEqual(Bytes(Hash(body)).Take(3)))continue;
            id=IdOf(body.Skip(1).Take(32).ToArray());
            pin=Hex(body.Skip(33).Take(32).ToArray());secret=Hex(body.Skip(65).ToArray());return true;
        }
        return false;
    }
    // Only this computer can show such a proof, so a copy of it is useless on another one.
    static string Proof(string secret,string id)=>Hash(Encoding.UTF8.GetBytes(secret+"|"+id)).Substring(0,32);
    // One line is one person. A single number creates so many keys without notes.
    public static string[] Guests(string text){
        var lines=(text??"").Split('\n').Select(l=>Clip(new string(l.Where(c=>!char.IsSurrogate(c)).ToArray()),80).Trim()).Where(l=>l!="").ToArray();
        if(lines.Length==1&&int.TryParse(lines[0],NumberStyles.None,CultureInfo.InvariantCulture,out int count))lines=count>500?new string[501]:Enumerable.Repeat("",count).ToArray();
        if(lines.Length==0)throw new IOException(L("Напиши, для кого ключи, или просто их количество","Write who the keys are for, or just their number"));
        if(lines.Length>500)throw new IOException(L("За один раз можно создать до 500 ключей","Up to 500 keys can be created at once"));
        return lines;
    }
    static string NewSecret(){
        var bytes=new byte[10];using(var random=RandomNumberGenerator.Create())random.GetBytes(bytes);return Hex(bytes);
    }
    void RequireOwner(){if(!Host)throw new InvalidOperationException(L("Список доступен администратору.","Only the administrator can change the list."));}
    public Ticket[] Issue(Group g,string[] notes){
        RequireOwner();
        int number=Tickets.Select(t=>t.Number).DefaultIfEmpty().Max();
        var fresh=notes.Select(note=>new Ticket{Secret=NewSecret(),Group=g.Key,Note=note,Number=++number}).ToArray();
        Tickets=Tickets.Concat(fresh).ToArray();Save();return fresh;
    }
    // The person has a new computer. The old one leaves the list as soon as the new one shows this key.
    public Ticket Reissue(string id){
        RequireOwner();
        Tickets=Tickets.Where(t=>!(t.Free&&t.Old==id)).ToArray();
        var t=Issue(GroupOf(id),new[]{Peers[id]})[0];t.Old=id;Save();return t;
    }
    public void Void(Ticket t){
        RequireOwner();
        if(!t.Free)throw new IOException(L("Этот ключ уже использован. Закрой доступ самому игроку.","This key is already used. Close the access of the player instead."));
        Tickets=Tickets.Where(x=>x!=t).ToArray();Save();
    }
    public static string Day(DateTime until)=>until==DateTime.MaxValue?L("без срока","no end date"):until==DateTime.MinValue?L("закрыт","closed"):until.ToLocalTime().AddSeconds(-1).ToString("dd.MM.yyyy");
    const string Address="https://github.com/Broke-friends/BeerDig-launcher/releases/latest/download/"+Archive;
    public string Letter(Ticket t){
        var until=t.Old!=""?UntilOf(t.Old):Groups.First(g=>g.Key==t.Group).Until;string end=until==DateTime.MaxValue?"":L("Доступ до ","Access until ")+Day(until)+".\r\n";
        return L("Приглашение в закрытый тест BigDig\r\n\r\n1. Скачай лаунчер: ","Invitation to the closed test of BigDig\r\n\r\n1. Download the launcher: ")+Address+
            L("\r\n2. Распакуй архив в постоянную папку и запусти BigDigLauncher.exe.\r\n3. Вставь ключ, напиши своё имя и нажми «Войти».\r\n\r\nКлюч (одноразовый, никому его не передавай):\r\n","\r\n2. Unpack the archive into a permanent folder and start BigDigLauncher.exe.\r\n3. Paste the key, enter your name and press \"Join\".\r\n\r\nKey (works once, don't give it to anybody):\r\n")+Code(t)+"\r\n\r\n"+end;
    }
    // For a mail service or a spreadsheet. A name that looks like a formula must stay a text.
    public string Table(Group g){
        string cell(string text)=>"\""+(text.Length>0&&"=+-@\t".IndexOf(text[0])>=0?"'":"")+text.Replace("\"","\"\"")+"\"";
        var rows=new List<string>{string.Join(";",new[]{"№",L("Кому","For"),L("Ключ","Key"),L("Группа","Group"),L("Доступ до","Access until"),L("Состояние","Status")}.Select(cell))};
        foreach(var t in Tickets.Where(t=>t.Group==g.Key))
            rows.Add(string.Join(";",new[]{t.Number.ToString(),t.Note,t.Free?Code(t):"",g.Team?L("Команда","Team"):g.Name,Day(t.Free?g.Until:UntilOf(t.Peer)),t.Free?L("свободен","free"):L("использован: ","used: ")+(Peers.TryGetValue(t.Peer,out var name)?name:"")}.Select(cell)));
        return string.Join("\r\n",rows)+"\r\n";
    }

    // ---- The player's side of a key
    string ticket="";DateTime asked;int knocks;
    public bool KeyWaits=>ticket!="";
    public bool KeyRefused { get; private set; }
    // An unknown computer is disconnected at once. Several short connections mean that the administrator does not know the key.
    public bool Rejected=>KeyWaits&&!Linked&&knocks>3&&(DateTime.UtcNow-asked).TotalSeconds>20;
    string Label=>session+(ticket==""?"":" ~"+Proof(ticket,Id));
    public void Join(string text,string nickname){
        if(Host)throw new InvalidOperationException();
        if(!ReadCode(text,out string id,out string pin,out string secret))throw new IOException(L("В ключе ошибка. Скопируй его целиком и вставь ещё раз.","There is a mistake in the key. Copy the whole key and paste it again."));
        string name=string.IsNullOrWhiteSpace(nickname)?null:RequireName(nickname);
        bool first=string.IsNullOrEmpty(Pin);
        if(id==Id||!first&&(Pin!=pin||Publisher!=id))throw new IOException(L("Этот ключ от другой команды. Распакуй лаунчер в новую папку и введи ключ там.","This key belongs to another team. Unpack the launcher into a new folder and enter the key there."));
        if(first){Publisher=id;Pin=pin;Peers=new Dictionary<string,string>{{id,"BigDig"}};}
        ticket=secret;asked=DateTime.UtcNow;knocks=0;KeyRefused=false;
        if(name!=null&&name!=Shown){wish=name;stamp=Clock().Ticks;NameRefused=false;}
        Save();Inspect();Sync();Seek(15);
    }

    // ---- The administrator's side
    // A new computer shows its key in the name of the device, the others in the report of the launcher.
    bool Admit(){
        if(!Tickets.Any(t=>t.Free))return false;
        bool changed=false;
        foreach(var row in Get("cluster/pending/devices")){
            var data=row.Value as Dictionary<string,object>;
            var shown=Regex.Match(data!=null&&data.TryGetValue("name",out var name)?name as string??"":""," ~([0-9A-F]{32})$");
            if(!shown.Success||Peers.ContainsKey(row.Key))continue;
            var t=Tickets.FirstOrDefault(x=>x.Free&&Proof(x.Secret,row.Key)==shown.Groups[1].Value);
            if(t==null)continue;
            Claim(t,RequireId(row.Key),shown.Groups[1].Value);changed=true;
        }
        return changed;
    }
    void Claim(Ticket t,string id,string proof){
        t.Peer=id;t.Used=Clock();
        var seat=SeatOf(id).Copy();string name=Peers.TryGetValue(id,out var known)?known:null;
        if(t.Old!=""&&t.Old!=id&&Peers.ContainsKey(t.Old)){
            seat=SeatOf(t.Old).Copy();seat.Stamp=0;name=Peers[t.Old];
            bool editor=IsEditor(t.Old);Expel(t.Old);
            if(editor)grants[id]=Guid.NewGuid().ToString("N");
        }else{seat.Group=t.Group;seat.Until=null;}
        if(name==null){
            seat.Auto=true;
            for(int n=t.Number;name==null||Taken(name,id);n++)name=L("Новый игрок ","New player ")+n;
        }
        seat.Proof=proof;seat.Wrong=false;
        seats=With(seats,id,seat);Peers=With(Peers,id,name);
    }
    void Expel(string id){
        Peers=Without(Peers,id);seats=Without(seats,id);
        grants.Remove(id);receipts.Remove(id);cancelled.Remove(id);ClearTransfer(id);
        Tickets=Tickets.Where(t=>t.Peer!=id&&!(t.Free&&t.Old==id)).ToArray();
    }
    // New names and keys from the people who are already in the list.
    bool Heed(){
        bool changed=false;
        foreach(var p in Roster.Where(p=>!p.Owner&&Peers.ContainsKey(p.Id))){
            var seat=SeatOf(p.Id);
            if(p.Stamp!=0&&p.Stamp!=seat.Stamp){
                string name=CleanName(p.Wish),old=Peers[p.Id];
                seat=seat.Copy();seat.Stamp=p.Stamp;seat.Refused=name==null||Taken(name,p.Id);
                if(!seat.Refused&&name!=old){seat.Was=seat.Auto?"":old;seat.Auto=false;Peers=With(Peers,p.Id,name);}
                seats=With(seats,p.Id,seat);changed=true;
            }
            if(p.Proof!=""&&p.Proof!=seat.Proof){
                var t=Tickets.FirstOrDefault(x=>(x.Free||x.Peer==p.Id)&&Proof(x.Secret,p.Id)==p.Proof);
                // A key of testers must not take the rights of a publisher away by mistake.
                if(t!=null&&t.Free&&!IsEditor(p.Id))Claim(t,p.Id,p.Proof);
                else{seat=seat.Copy();seat.Proof=p.Proof;seat.Wrong=t==null||t.Free;seats=With(seats,p.Id,seat);}
                changed=true;
            }
        }
        return changed;
    }
    // The passes are written again four times a day, so everybody who is online always has a fresh one.
    static readonly long Shift=TimeSpan.TicksPerHour*6;
    string rules="";
    string Rules()=>Clock().Ticks/Shift+" "+string.Join(" ",Peers.Keys.Where(Ended));
    void Tend(){
        bool people=Admit()|Heed();string now=Rules();
        if(!people&&now==rules)return;
        rules=now;
        if(people){Save();Survey(null);}
        WriteProfiles();Sync();
    }
    void Changed(){Save();Survey(null);WriteProfiles();rules=Rules();Sync();}
    public void SaveGroup(Group g){
        RequireOwner();
        g.Name=RequireName(g.Name);
        if(Groups.Any(x=>x.Key!=g.Key&&(x.Team?"Команда,Team".Split(',').Contains(g.Name,StringComparer.OrdinalIgnoreCase):x.Name.Equals(g.Name,StringComparison.OrdinalIgnoreCase))))throw new IOException(L("Группа с таким названием уже есть","There is already a group with this name"));
        if(g.Days<1||g.Days>90)throw new IOException(L("Без связи можно разрешить от 1 до 90 дней","Between 1 and 90 days without a connection are possible"));
        if(g.Branches.Length==0)throw new IOException(L("Выбери хотя бы одну ветку","Choose at least one branch"));
        if(g.Key=="")g.Key=Guid.NewGuid().ToString("N").Substring(0,8);
        Groups=Groups.Any(x=>x.Key==g.Key)?Groups.Select(x=>x.Key==g.Key?g:x).ToArray():Groups.Concat(new[]{g}).ToArray();
        Changed();
    }
    // Everybody in the group leaves the list and the keys stop working.
    public void DropGroup(Group g){
        RequireOwner();if(g.Team)throw new InvalidOperationException();
        foreach(string id in Peers.Keys.Where(id=>SeatOf(id).Group==g.Key).ToArray())Expel(id);
        Tickets=Tickets.Where(t=>t.Group!=g.Key).ToArray();Groups=Groups.Where(x=>x.Key!=g.Key).ToArray();
        Changed();
    }

    // ---- The pass: a small signed file next to the game. The game can check it without a connection.
    XElement Pass(string id){
        var g=id==Id?Groups[0]:GroupOf(id);var issued=new DateTime(Clock().Ticks/Shift*Shift,DateTimeKind.Utc);
        var pass=new XElement("pass",new XAttribute("id",id),new XAttribute("name",id==Id?Name:Peers[id]),new XAttribute("group",g.Name),new XAttribute("issued",issued));
        if(g.Team)return pass;
        pass.Add(new XAttribute("valid",issued.AddTicks(Shift).AddDays(g.Days)));
        if(UntilOf(id)!=DateTime.MaxValue)pass.Add(new XAttribute("until",UntilOf(id)));
        return pass;
    }
    string passText="";
    public DateTime Until { get; private set; }=DateTime.MaxValue; // the end of the access
    public DateTime Valid { get; private set; }=DateTime.MaxValue; // the limit without a connection
    public string Place { get; private set; }=""; // the name of the player's group
    public bool Over=>!Host&&Clock()>=Until;
    public bool Stale=>!Host&&!Over&&Clock()>=Valid;
    static DateTime Moment(XElement e,string name,DateTime other)=>e.Attribute(name) is XAttribute a?XmlConvert.ToDateTime(a.Value,XmlDateTimeSerializationMode.Utc):other;
    void TakePass(XElement profile){
        var package=profile.Element("pass")?.Element("package");string text=package?.ToString()??"";
        if(text!=passText){
            var pass=package==null?new XElement("pass"):Open(package);
            if(package!=null&&(pass.Name!="pass"||(string)pass.Attribute("id")!=Id))throw new IOException(L("Получен чужой профиль","Received a profile of another player"));
            Until=Moment(pass,"until",DateTime.MaxValue);Valid=Moment(pass,"valid",DateTime.MaxValue);Place=(string)pass.Attribute("group")??"";passText=text;
        }
        HandOut();
    }
    void HandOut(){
        if(passText=="")return;
        foreach(var b in Branches.Where(b=>b.Pass!=passText&&b.Playable))
            try{Write(Path.Combine(b.Game,PassFile),passText);b.Pass=passText;}catch(IOException){}catch(UnauthorizedAccessException){} // the game is reading it, again at the next question
    }
    void OwnPass(){if(Host){passText=Sign(Pass(Id)).ToString();HandOut();}}

    // ---- Settings
    static XAttribute Maybe(string name,object value,bool write)=>write?new XAttribute(name,value):null;
    IEnumerable<XAttribute> SeatData(string id){
        var s=SeatOf(id);
        return new[]{Maybe("group",s.Group,s.Group!=""),s.Until is DateTime t?new XAttribute("until",t):null,Maybe("stamp",s.Stamp,s.Stamp!=0),Maybe("was",s.Was,s.Was!=""),Maybe("auto",1,s.Auto)}.Where(a=>a!=null);
    }
    IEnumerable<XObject> AccessData(){
        if(!Host)return new XObject[]{Maybe("wish",wish,stamp!=0),Maybe("stamp",stamp,stamp!=0),Maybe("ticket",ticket,ticket!="")}.Where(a=>a!=null);
        return new XObject[]{Maybe("title",Nick,Nick!="")}.Where(a=>a!=null)
            .Concat(Groups.Where(g=>!g.Team).Select(g=>new XElement("group",new XAttribute("key",g.Key),new XAttribute("name",g.Name),new XAttribute("days",g.Days),
                new XAttribute("branches",string.Join(" ",g.Branches.Select(b=>b==""?MainName:b))),g.Until==DateTime.MaxValue?null:new XAttribute("until",g.Until))))
            .Concat(Tickets.Select(t=>new XElement("ticket",new XAttribute("secret",t.Secret),new XAttribute("number",t.Number),Maybe("group",t.Group,t.Group!=""),Maybe("note",t.Note,t.Note!=""),
                Maybe("peer",t.Peer,!t.Free),Maybe("used",t.Used,!t.Free),Maybe("old",t.Old,t.Old!=""))));
    }
    void LoadAccess(XElement x){
        string text(XElement e,string name)=>(string)e.Attribute(name)??"";
        if(!Host){wish=text(x,"wish");stamp=(long?)x.Attribute("stamp")??0;ticket=text(x,"ticket");asked=DateTime.UtcNow;return;}
        Nick=text(x,"title");
        Groups=Groups.Concat(x.Elements("group").Where(e=>ValidKey(text(e,"key"))).Select(e=>new Group{Key=text(e,"key"),Name=text(e,"name"),Days=(int)e.Attribute("days"),
            Until=Moment(e,"until",DateTime.MaxValue),Branches=text(e,"branches").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Select(b=>b==MainName?"":b).ToArray()})).ToArray();
        Tickets=x.Elements("ticket").Select(e=>new Ticket{Secret=text(e,"secret"),Number=(int)e.Attribute("number"),Group=text(e,"group"),Note=text(e,"note"),Peer=text(e,"peer"),Used=Moment(e,"used",default(DateTime)),Old=text(e,"old")}).ToArray();
        foreach(var e in x.Elements("peer"))seats[text(e,"id")]=new Seat{Group=text(e,"group"),Until=e.Attribute("until")==null?(DateTime?)null:Moment(e,"until",DateTime.MinValue),Stamp=(long?)e.Attribute("stamp")??0,Was=text(e,"was"),Auto=e.Attribute("auto")!=null};
    }
}
}
