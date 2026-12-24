using System;
using System.IO;
using System.Linq;
namespace BigDig{
class Full {
 static void Main(string[] args){
  try{
   var dir=Guid.NewGuid().ToString("N");Console.WriteLine(dir);
   using(var a=new Station(dir,true,Path.GetFullPath(args[0]))){
     a.Publish(args[1],"local-check","BigDig");
     var doc=a.Read(a.Cache);Console.WriteLine("OK "+doc.Elements("file").Count()+" files, bytes "+doc.Elements("file").Sum(f=>(long)f.Attribute("bytes")));
   }
  }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
 }
}
}