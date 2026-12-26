using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Xml;
using System.Xml.Linq;

namespace BigDig {
// The state and profile folders carry the small control messages independently
// of the upload folder. Each direction has just one writer.
sealed partial class Station {
    readonly Dictionary<string,string> cancelled=new Dictionary<string,string>();
    readonly Dictionary<string,string> ready=new Dictionary<string,string>();
    public string Cancelled {get;private set;}
    public bool CanCancelUpload {get;private set;}
    string cancelFile=>PathIn("withdraw.txt");
    Delivery outgoing;
    bool Withdrawing=>outgoing?.Phase=="cancel";
    static bool Token(string s)=>Guid.TryParseExact(s,"N",out _);
    static string Value(Dictionary<string,string> values,string key)=>values.TryGetValue(key,out var v)?v:"";
    // The full manifest stays parked while the engine indexes the game. Only this
    // short announcement is needed to show the owner which submission to cancel.
    void AnnounceUpload(string confirm=null){
        var draft=CanPublish?Outgoing():null;
        var id=(string)draft?.Attribute("submission");
        outgoing=null;
        if(Token(id)&&id!=Receipt){
            outgoing=new Delivery{Peer=Publisher,Channel=Grant,Request=id,Managed=(string)draft.Attribute("handoff")=="1",
                Build=Title(draft),Total=Weight(draft),Step=Step.Preparing};
            if(File.Exists(cancelFile)&&File.ReadAllText(cancelFile)==id)outgoing.Phase="cancel";
            else if(confirm==id)outgoing.Phase="commit";
        }
        Deliveries=outgoing==null?new Delivery[0]:new[]{outgoing};
        Inspect();
    }
    XElement Signal(){
        var t=outgoing;
        if(t==null||!t.Managed)return null;
        return new XElement("upload",new XAttribute("grant",t.Channel),new XAttribute("submission",t.Request),
            new XAttribute("build",t.Build),new XAttribute("size",t.Total),new XAttribute("phase",t.Phase));
    }
    Delivery SignalFrom(string id,string grant){
        try{
            var info=new FileInfo(Path.Combine(StateOf(id),StateFile));
            if(!info.Exists||info.Length>1048576)return null;
            using(var reader=XmlReader.Create(info.FullName,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit})){
                var e=XElement.Load(reader).Element("upload");
                string req=(string)e?.Attribute("submission");
                if(!Token(req)||(string)e.Attribute("grant")!=grant||Value(receipts,id)==req)return null;
                long.TryParse((string)e.Attribute("size"),out long size);
                return new Delivery{Peer=id,Name=Peers[id],Incoming=true,Managed=true,Channel=grant,Request=req,
                    Build=Clip((string)e.Attribute("build"),90),Total=Math.Max(0,size),Phase=(string)e.Attribute("phase")??""
                };
            }
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is XmlException){return null;}
    }
    public void CancelUpload(Delivery t){
        if(!Host){
            if(t==null||!t.Managed||t.Peer!=Publisher||t.Channel!=Grant||Pending!=t.Request||outgoing==null||outgoing.Phase!=""&&refusal!=t.Request)
                throw new InvalidOperationException(L("Отправка уже завершена","The upload has already finished"));
            // Persist first, so restarting offline cannot turn a withdrawal into a commit.
            Write(cancelFile,t.Request);
            AnnounceUpload();
            Sync();
            // Pausing a folder alone leaves previously requested blocks in the transport queue.
            if(Running)Redial(Publisher);
            return;
        }
        if(t==null||!grants.TryGetValue(t.Peer,out string grant)||grant!=t.Channel||!Token(t.Request)||Value(receipts,t.Peer)==t.Request)
            throw new InvalidOperationException(L("Эта передача уже завершена","This transfer is no longer active"));
        var current=SignalFrom(t.Peer,grant);
        string actual=current?.Request??(string)Draft(Path.Combine(Upload(grant),UploadManifest))?.Attribute("submission");
        if(actual!=t.Request)throw new InvalidOperationException(L("Отправка изменилась","The upload changed"));
        // Retire this upload folder. Its partial files and queued packets cannot
        // ever be taken for another submission, even after a restart.
        string oldCancel=Value(cancelled,t.Peer);
        cancelled[t.Peer]=t.Request;
        grants[t.Peer]=Guid.NewGuid().ToString("N");
        try{Save();}
        catch{grants[t.Peer]=grant;cancelled[t.Peer]=oldCancel;throw;}
        ClearTransfer(t.Peer);
        WriteProfiles();Sync();
        if(Running&&current?.Phase!="cancel"&&current?.Phase!="commit")Redial(t.Peer);
        Retire(grant);
    }
    void ClearTransfer(string id){
        ready.Remove(id);refusals.Remove(id);traces.Remove(id);
        Deliveries=Deliveries.Where(x=>x.Peer!=id).ToArray();
    }
    void Retire(string grant){
        if(!Token(grant)||grant==Grant||grants.ContainsValue(grant))return;
        try{CleanSoon(Upload(grant));}
        catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){
            Report(L("Отправка остановлена. Не удалось очистить временные файлы.","Upload stopped. Could not clear temporary files."));
        }
    }
}
}
