using System;
using System.IO;
using UnityEngine;
namespace TaoyuanTogether
{
    internal sealed partial class Session
    {
        // Never publish a cutscene actor's staging positions as normal movement.
        // Scene travel still routes farm/mine state. Cinematic visibility has
        // its own ordered notification, so a late pose cannot unhide anyone.
        double stageEnds;
        internal void SceneVisibility(){
            if(!Online)return;
            bool staged=!Player||Player.currentGameState is MainGameState.Timeline or MainGameState.Transition;
            if(staged)stageEnds=Now+.28;
            bool hide=staged||Now<stageEnds;
            if(Self.Cinematic==hide)return;
            Self.Cinematic=hide;
            if(hide)Self.Bubble=null;
            NewView();Village.Force();
            uint n=Self.CinematicMark=++seq;
            void Status(BinaryWriter w){w.Write(Self.Id);w.Write(n);w.Write(hide);}
            if(Host)Cast(Op.Cinematic,Status);else Send(Op.Cinematic,Status);
        }
        void SceneWelcome(Member joined){
            foreach(var player in People.Values)if(player.Ready&&player.Cinematic&&player!=joined)
                SendTo(joined,Op.Cinematic,w=>{w.Write(player.Id);w.Write(player.CinematicMark);w.Write(true);});
        }
        void ReadCinematic(Member sender,BinaryReader r){
            byte id=r.ReadByte();uint n=r.ReadUInt32();bool hide=r.ReadBoolean();r.End();
            Packet.Require(!Host||sender.Id==id);
            if(!People.TryGetValue(id,out var actor)||actor==Self||!actor.Ready||n<=actor.CinematicMark)return;
            actor.CinematicMark=n;actor.Cinematic=hide;actor.Talking=-1;
            if(actor.Sequence<n)actor.Sequence=n;
            actor.Bubble=null;actor.LastVisual=actor.LastPose=actor.OverviewAt=0;
            actor.Replica?.Update(false);
            if(Host)Cast(Op.Cinematic,w=>{w.Write(id);w.Write(n);w.Write(hide);},actor);
            else if(actor==Owner&&!hide)Village.ResumeView();
            if(!hide)NewView();
        }
    }
}
