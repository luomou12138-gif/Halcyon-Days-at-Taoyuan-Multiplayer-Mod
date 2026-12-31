using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TaoyuanTogether
{
    internal sealed partial class Session
    {
        internal const int ChatLimit=120,ChatCapacity=100;
        internal readonly record struct ChatMessage(byte Id,string Name,string Body,string Time,double Added,long Number,bool IsTrade=false);
        internal readonly List<ChatMessage> ChatLog=new(ChatCapacity);
        internal long ChatRevision;
        double nextSpeech;
        internal void ClearChat(){
            ChatLog.Clear();ChatRevision++;nextSpeech=0;
            Panel.ClearBubbles();Panel.ResetChat();
        }
        internal static string MessageBody(string value){
            if(string.IsNullOrWhiteSpace(value))return "";
            var buffer=new StringBuilder(Math.Min(ChatLimit,value.Length));
            bool gap=false;
            foreach(char c in value){
                if(char.IsWhiteSpace(c)){gap=buffer.Length>0;continue;}
                if(char.IsControl(c)||char.IsSurrogate(c)||c=='<'||c=='>'||
                    char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)continue;
                if(gap&&buffer.Length+1<ChatLimit)buffer.Append(' ');
                gap=false;buffer.Append(c);
                if(buffer.Length==ChatLimit)break;
            }
            return buffer.ToString();
        }
        internal bool Say(string input){
            if(!Online)return false;
            var body=MessageBody(input);if(body.Length==0)return false;
            if(Now<nextSpeech){Panel.ChatIssue(Loc.T("发言太快了，稍后再发。","Slow down. Try again shortly."));return false;}
            if(Host)BroadcastLine(Self,body);
            else if(!SendData(remote,Packet.Make(Op.Chat,w=>w.Text(body,ChatLimit)))){
                Panel.ChatIssue(Loc.T("这句没有发出，已保留草稿。","Not sent. Draft kept."));return false;
            }
            nextSpeech=Now+.64;return true;
        }
        void AppendLine(Member speaker,string body){
            if(body.Length==0||speaker==null||!speaker.Ready||speaker.Id>=Capacity)return;
            if(ChatLog.Count==ChatCapacity)ChatLog.RemoveAt(0);
            ChatLog.Add(new ChatMessage(speaker.Id,speaker.Name,body,DateTime.Now.ToString("HH:mm"),Now,++ChatRevision));
            Panel.Hear(speaker,body,Now);
        }
        void BroadcastLine(Member speaker,string body){
            // The room assigns the sender. No display name or seat is accepted
            // from a guest. Everyone, including the author, sees one echo.
            Cast(Op.Chat,w=>{w.Write(speaker.Id);w.Text(body,ChatLimit);});
            AppendLine(speaker,body);
        }
        void ReadChat(Member from,BinaryReader r){
            if(Host){
                string text=MessageBody(r.Text(ChatLimit));r.End();
                if(text=="")return;
                if(!from.Speech.Allow(Now,6,3)){Notice(from,Loc.T("发言太快，请稍后再发。","Slow down. Try again shortly."));return;}
                BroadcastLine(from,text);
            }else{
                byte id=r.ReadByte();var body=MessageBody(r.Text(ChatLimit));r.End();
                if(People.TryGetValue(id,out var speaker))AppendLine(speaker,body);
            }
        }
    }
}
