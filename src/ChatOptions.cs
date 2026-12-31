using System;
using System.IO;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Session
    {
        // Private, locally formatted confirmations. No room broadcast or avatar bubble.
        internal void TradeNotice(int item,int quantity,string partner=null){
            if(Panel.TradesHidden||!Online||quantity<=0)return;
            string itemLabel=SharedWorld.ItemName(item)+" × "+quantity;
            string body=partner==null
                ?Loc.T("换得 ","Traded for ")+itemLabel
                :partner+Loc.T(" 已成交，货款 "," traded. Proceeds ")+itemLabel;
            body+=Loc.T("，到市场领取。",". Collect in Market.");
            if(ChatLog.Count>=ChatCapacity)ChatLog.RemoveAt(0);
            ChatLog.Add(new ChatMessage(0,Loc.T("交易所","Market"),MessageBody(body),
                DateTime.Now.ToString("HH:mm"),Now,++ChatRevision,true));
            if(Panel.Open&&Panel.Tab==6)Note(body,4);
        }
    }

    internal sealed partial class Panel
    {
        bool hideFeed,hideTrades;
        internal bool TradesHidden=>hideTrades;
        static string ChatOptionsPath=>Path.Combine(Profiles.Root,"chat-display.txt");
        void ReadChatOptions(){
            try{
                if(!File.Exists(ChatOptionsPath))return;
                var text=File.ReadAllText(ChatOptionsPath).Trim();
                if(!int.TryParse(text,out int bits)||bits<0||bits>7)return;
                hideFeed=(bits&1)!=0;hideTrades=(bits&2)!=0;muteHeads=(bits&4)!=0;
            }catch(Exception e){Entry.Warn("Chat display settings",e);}
        }
        void StoreChatOptions(){
            int bits=(hideFeed?1:0)|(hideTrades?2:0)|(muteHeads?4:0);
            try{Profiles.SafeWrite(ChatOptionsPath,bits.ToString(System.Globalization.CultureInfo.InvariantCulture));}
            catch(Exception e){
                Entry.Warn("Chat display settings",e);
                room.Note(Loc.T("本次已生效，无法保存聊天设置。","Using chat settings for this session only."));
            }
        }
        void DisplayToggles(float x,float y){
            if(Button(x,y,136,28,hideFeed?Loc.T("聊天显示  关","Chat feed off"):Loc.T("聊天显示  开","Chat feed on"),!hideFeed)){
                hideFeed=!hideFeed;StoreChatOptions();
            }
            if(Button(x+143,y,136,28,hideTrades?Loc.T("交易提醒  关","Trades off"):Loc.T("交易提醒  开","Trades on"),!hideTrades)){
                hideTrades=!hideTrades;StoreChatOptions();
            }
            if(Button(x+286,y,138,28,muteHeads?Loc.T("头顶气泡  关","Bubbles off"):Loc.T("头顶气泡  开","Bubbles on"),!muteHeads)){
                muteHeads=!muteHeads;ClearBubbles();StoreChatOptions();
            }
        }
    }
}
