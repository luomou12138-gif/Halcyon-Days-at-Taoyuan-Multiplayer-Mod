using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using X.Save;

namespace TaoyuanTogether
{
    // Only ask the native loader to inspect a private copy. No parsing or rewriting
    // of the game's on-disk format. The hook remains inert outside this scope.
    internal static class RoleData
    {
        static string reading;
        static DataSlot found;
        internal static void ReadSlot(string path,DataSlot data){
            if(reading!=null&&data!=null&&string.Equals(Path.GetFullPath(path),reading,StringComparison.OrdinalIgnoreCase))
                found=data;
        }
        internal static DataSlot Read(string path)=>Read(path,out _);
        internal static DataSlot Read(string path,out SaveFileInfo info){
            if(reading!=null||!File.Exists(path)||new FileInfo(path).Length<8192)throw new InvalidDataException(Loc.T("无法读取角色档。","Cannot read character save."));
            string dir=Path.Combine(Profiles.Root,"Exchange",Guid.NewGuid().ToString("N"))+Path.DirectorySeparatorChar;
            Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,"source.save");
            try{
                File.Copy(path,file);
                reading=Path.GetFullPath(file);found=null;
                var slots=SaveLoadUtils.GetAllSaveFiles(dir);
                if(slots==null||slots.Count!=1||found?.dataDict==null||found.dataDict.Count==0)
                    throw new InvalidDataException(Loc.T("游戏未能识别该存档。","The game did not recognize this save."));
                info=slots[0];return found;
            }finally{
                reading=null;found=null;
                try{File.Delete(file);Directory.Delete(dir,false);}catch(IOException){}
            }
        }
    }
}
