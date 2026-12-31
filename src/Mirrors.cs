using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using X.Transition;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal static partial class Profiles
    {
        internal const string MirrorFile="mirror.save",OnlineFile=Committed;
        internal sealed class MirrorEntry
        {
            internal Guid World;
            internal string Name,Host;
            internal DateTime Date;
        }
        internal static string VisitorDirectory(Guid world)
        {
            // A player.id is stable across changing names and connection types. Preserve
            // the existing directory when upgrading a pre-0.6 visitor on this machine.
            string home=Path.Combine(Root,"Visitors",world.ToString("N"));
            string identity=LocalKey(),marker=Path.Combine(home,"owner.id");
            if(File.Exists(Path.Combine(home,Committed))){
                // Only the original player.id may adopt an unowned legacy world.
                // Listing mirrors from a second Steam account must never claim it.
                if(!File.Exists(marker)){
                    var primary=Path.Combine(Root,"player.id");
                    if(!File.Exists(primary)||File.ReadAllText(primary).Trim()!=identity)
                        return Path.Combine(home,identity)+Path.DirectorySeparatorChar;
                    return home+Path.DirectorySeparatorChar;
                }
                if(File.ReadAllText(marker).Trim()==identity)return home+Path.DirectorySeparatorChar;
            }
            return Path.Combine(home,identity)+Path.DirectorySeparatorChar;
        }
        internal static List<MirrorEntry> Mirrors()
        {
            var result=new List<MirrorEntry>();
            ulong user=Session.I.MirrorAccount();
            var path=Path.Combine(Root,"Visitors");if(!Directory.Exists(path))return result;
            foreach(var d in new DirectoryInfo(path).EnumerateDirectories()){
                if((d.Attributes&FileAttributes.ReparsePoint)!=0||!Guid.TryParseExact(d.Name,"N",out var id))continue;
                string dir=VisitorDirectory(id),file=Path.Combine(dir,Committed);
                if(!File.Exists(file)||new FileInfo(file).Length<8192||!HasReceipt(dir,id,user))continue;
                var item=new MirrorEntry{World=id,Date=File.GetLastWriteTime(file),Host=Loc.T("农场 ","Farm ")+d.Name.Substring(0,6),Name=Loc.T("访客","Guest")};
                var meta=Path.Combine(dir,"traveler.json");
                if(File.Exists(meta))try{
                    var cargo=System.Text.Json.JsonSerializer.Deserialize<Traveler.Cargo>(File.ReadAllText(meta));
                    if(cargo?.Profile!=LocalKey()||cargo.World!=id)continue;
                    if(!string.IsNullOrWhiteSpace(cargo.Host))item.Host=Packet.Clean(cargo.Host,16);
                    if(!string.IsNullOrWhiteSpace(cargo.Name))item.Name=Packet.Clean(cargo.Name,16);
                    item.Date=cargo.LastSave.ToLocalTime();
                }catch(Exception e){Entry.Warn(Loc.T("访客信息暂不可读","Guest record unreadable"),e);}
                result.Add(item);
            }
            return result.OrderByDescending(i=>i.Date).ToList();
        }
        internal static bool EnterMirror(Guid world)
        {
            var room=Session.I;
            var menu=Obj.FindObjectOfType<MenuRecoredManager>(true);
            if(!menu||!IsMenu||InVisit||room.Active||world==Guid.Empty)return false;
            try{
                var account=room.MirrorAccount();
                World=world;VisitorFolder=VisitorDirectory(world);
                if(!HasReceipt(VisitorFolder,world,account))throw new InvalidOperationException(Loc.T("请用原账号先联网回到这座农场，验证后再离线游玩。","Revisit this farm online with the original account to play offline."));
                string online=Path.Combine(VisitorFolder,OnlineFile);
                if(!File.Exists(online)||new FileInfo(online).Length<8192)throw new InvalidDataException(Loc.T("这座农场还没有可用的访客档。","No guest save for this farm yet."));
                Traveler.Prepare(true);
                VisitorFile=MirrorFile;
                OpenHome(null,false);
                string mirror=Path.Combine(VisitorFolder,MirrorFile);
                if(!File.Exists(mirror)||!Traveler.HasIndependentWorld){
                    File.Copy(online,mirror+".new",true);File.Move(mirror+".new",mirror,true);
                }
                if(new FileInfo(mirror).Length<8192)throw new InvalidDataException(Loc.T("镜像文件未完整保存。","Mirror did not finish saving."));
                Personal.Preflight(RoleData.Read(mirror));
                Imported=Returning=Writing=Entered=false;InVisit=true;
                LastWrite=Session.Now;LastSaved=File.GetLastWriteTime(mirror).ToString("HH:mm:ss");
                DataSlotIndex.SetSelectSaveFileName(MirrorFile);
                room.BeginMirror(account);room.Panel.Hide();menu.StartCoroutine(menu.LoadPersistantScene());
                Entry.Info(Loc.T("正在进入该农场的离线访客镜像。","Opening this farm's offline mirror."));return true;
            }catch(Exception e){Reset();Entry.Warn(Loc.T("载入镜像","Load mirror"),e);room.Note(e is InvalidOperationException or InvalidDataException?e.Message:Loc.T("无法载入镜像，请保留现有存档并检查日志。","Cannot open mirror. Keep your saves and check the log."));room.Panel.LicenseNotice(e);return false;}
        }
        internal static bool TryLeaveMirror(bool show)
        {
            if(!Traveler.Mirroring||!Entered||Returning)return false;
            if(!Checkpoint(show))return false;
            SyncHome();Session.I.Note(HomeResult,9);
            Returning=true;Session.I.Panel.Hide();EventHandler.CallBackToMenuEvent();return true;
        }
    }
}
