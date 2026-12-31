using System;
using System.Collections.Generic;

namespace TogetherNotice
{
    // Each launcher sets the language only on the process it starts. This never
    // changes the language of the base game, the machine or another Steam app.
    internal static class LocalText
    {
#if TY_LAUNCHER
#if TY_ENGLISH
        internal static readonly bool English=true;
#else
        internal static readonly bool English=false;
#endif
#else
        internal static readonly bool English=Environment.GetEnvironmentVariable("TY_TOGETHER_UI")=="en";
#endif
        public const string Contact="luomou12138@Gmail.com";
        internal static readonly string[] Hours={"Zi","Chou","Yin","Mao","Chen","Si","Wu","Wei","Shen","You","Xu","Hai"};
        internal static string T(string zh,string en)=>English?en:zh;
#if !TY_LAUNCHER
        // Exact built-in status lines only. Player chat, names, journal data and
        // saved items do not enter this path, even if they match a status line.
        static class Notices {
            internal static readonly Dictionary<string,string> Other=Make();
            static Dictionary<string,string> Make(){
                var items=new Dictionary<string,string>(StringComparer.Ordinal);
                void Pair(string zh,string en){items[English?zh:en]=English?en:zh;}
                Pair("G  打开房主的箱子","G   Open host's chest");
                Pair("Steam 发送失败 (","Steam send failed (");
                Pair("Steam 已断开。","Steam disconnected.");
                Pair("Steam 建房失败，请重启 Steam 或用直连。","Steam hosting failed. Restart Steam or use Direct.");
                Pair("Steam 授权检查未通过","Steam license check failed");
                Pair("Steam 无法签发本次入房票据。","Steam could not issue a ticket.");
                Pair("Steam 未签发有效票据，请检查账号和游戏许可。","No Steam ticket. Check account and license.");
                Pair("Steam 未能连接到房主。","Steam could not reach the host.");
                Pair("Steam 账号已改变，请重新验证后加入。","Steam account changed. Verify again.");
                Pair("Steam 连接失败，请确认房间仍然开放。","Steam connection failed. Check the room is open.");
                Pair("Steam 连接已结束 (","Steam connection ended (");
                Pair("Steam 验证已结束，请重新登录。","Steam session ended. Sign in again.");
                Pair("上次操作未完成，已核对物品。","Last action incomplete. Items checked.");
                Pair("下次请读最新农场档。","Load the latest farm save next time.");
                Pair("不能接自己发布的订单。","You cannot take your own job.");
                Pair("与房主的连接超时。","Host connection timed out.");
                Pair("公共箱未能保存，本次存取已取消。","Could not save the shared chest. Transfer cancelled.");
                Pair("请房主读取最新同游档，再存取公共箱。","Load the latest co-op save to use shared storage.");
                Pair("房主正忙或存档未就绪，公共箱暂时只可查看。","Host busy or save unavailable. Shared chest is view only.");
                Pair("发言太快，请稍后再发。","Slow down. Try again shortly.");
                Pair("交接物品未能保存","Trade save failed");
                Pair("从剪贴板粘贴","Paste");
                Pair("从箱子取物","Withdraw");
                Pair("传物与市场","Trade & market");
                Pair("背包已满，腾出一格后可交易。","Bag full. Free a slot to trade.");
                Pair("对方背包已满，暂不能交易。","Their bag is full. Try again later.");
                Pair("有一方背包已满，交易已取消。","Trade canceled. One bag is full.");
                Pair("这是交易前的旧存档。请让房主读取最新的同游档后再传物。","Older save. Ask the host to load the latest co-op save.");
            Pair("传物已取消，未扣除物品。","Canceled. No items spent.");
                Pair("传物未完成，请重新发起。","Trade incomplete. Try again.");
                Pair("传物条件已改变。","Trade conditions changed.");
                Pair("传物记录无法写入。","Can't write trade record.");
                Pair("传物记录无法写入，请检查磁盘空间。","Could not save trades. Check disk space.");
                Pair("传物记录无法读取，已停用传物。","Cannot read trade records. Trades disabled.");
                Pair("传物邀请已失效。","Offer no longer valid.");
                Pair("传物邀请已过期。","Trade offer expired.");
                Pair("使用访客自己的家具摆放，需房主在同一农场或同一间屋内。","Place your own furniture while the host is on the same farm or in the room.");
                Pair("保密  ›","Private  ›");
                Pair("做房主请先正常读档，在能自由走动时按 F2 开房。","To host, load a save and press F2 when you can walk.");
                Pair("允许从背包存入普通物品。开启时自动允许查看，取出仍需单独授权。","Deposit ordinary items. Includes viewing, but withdrawals stay separate.");
                Pair("允许从访客箱取回和使用镜像中的特殊物品。结局物品单独控制。","Use special items from your mirror. Ending items have their own rule.");
                Pair("允许使用结局道具和触发相关剧情。仅在需要时为这位访客开启。","Allow ending items and events. Enable only when needed for this guest.");
                Pair("允许取出箱内普通物品。开启时自动允许查看，不会自动开放存入。","Withdraw ordinary items. Includes viewing, but deposits stay separate.");
                Pair("允许开采普通矿点、消耗自己的耀石开启普通门。首领门和钥匙按个人进度。","Mine ore and spend your own stones on gates. Boss access is personal.");
                Pair("允许用采收工具收获房主农场的作物。拾取地上物品需另外授权。","Harvest crops on the host's farm. Picking up drops is separate.");
                Pair("允许用镰刀、斧头和镐清理农场的杂物。成树由房主处理。","Clear weeds, stumps and rocks. The host handles mature trees.");
                Pair("允许锄地、播种、施肥和浇水。种子、肥料和水由操作者自己提供。","Till, sow, fertilize and water using your own supplies.");
                Pair("全员同意过夜","Everyone ready");
                Pair("全员同意过夜，稍后将自动保存并结算。","Everyone agreed. Saving and ending the day soon.");
                Pair("全员同意，即将一起过夜。","Everyone agreed. The day will end soon.");
                Pair("共同采矿","Mining");
                Pair("共同采矿与开门","Mine & open gates");
                Pair("关房重置权限","Resets on close");
                Pair("关闭网络","Close network");
                Pair("再次点击将跳过所有人的表决，等待安全保存后结算。","Click again to skip the vote. Everyone saves before the day ends.");
                Pair("农活确认超时，正在校对农田。","Farm reply late. Checking the field.");
                Pair("前一次操作尚未结束。","Previous action still pending.");
                Pair("加入农场","Join a farm");
                Pair("协议不匹配","Protocol mismatch");
                Pair("单机与访客进度无法衔接。","Cannot sync solo and guest progress.");
                Pair("即将结算","Night soon");
                Pair("原版农具拒绝了本次操作。","The game refused this tool action.");
                Pair("原版农具未执行","Native tool did not run");
                Pair("双方已验证，正在等房主确认","Verified. Waiting for host.");
                Pair("双方获准可近距离传物，也可发单、接单和领奖。关键道具禁止上架。","Trade nearby and use the job board. Key items cannot be rewards.");
                Pair("发布失败。关键、特殊和未收录的物品不能作奖励。","Key, special and unlisted items cannot be rewards.");
                Pair("发布需要传物与市场权限。","You need Trade & market access.");
                Pair("只能选择背包里的普通可交易物品，关键道具不能作奖励。","Choose an ordinary tradable item. No key items.");
                Pair("可返回「新建 / 续玩」。","Choose New / Resume instead.");
                Pair("同一房间掉线重连保留权限。关房后重置。","Access lasts until the room closes, even if a guest rejoins.");
                Pair("同场可见房主的地上物品。开放后，可靠近按 G 拾取普通物品。","See nearby drops. With permission, press G to pick up ordinary items.");
                Pair("同步中断，请核对双方模组和游戏版本。","Sync interrupted. Check game and mod versions.");
                Pair("地面物品只可见，需房主开放拾取。","Ask the host to enable pickup in Access.");
                Pair("地面物品已回收","Drop collected");
                Pair("地面物品默认只可见。拾取、摆放家具、开箱及存取需由你逐人授权。","Grant pickup, furniture and shared chest access per guest.");
                Pair("外网地址或端口格式不对。","Check public address and port format.");
                Pair("奖励不符合规则，已暂停结算。","Invalid reward. Payout paused.");
                Pair("奖励仍保留在市场。请在背包有空位且能够保存时领取。","Reward held. Free a bag slot and claim when safe.");
                Pair("奖励未入库，发布已取消。请检查背包和保存状态。","Reward not reserved. Check your bag and save.");
                Pair("女  ›","Female  ›");
                Pair("存入箱子","Deposit");
                Pair("对方已收下物品。","Item received by the other player.");
                Pair("对方正在处理其他物品。","Other player is handling items.");
                Pair("对方正忙、距离太远或物品不可传递。","Player busy, too far away, or item restricted.");
                Pair("对方没有本作的有效 Steam 许可。","Other player has no valid Steam license.");
                Pair("对方的 Steam 票据未通过验证。","Other player's Steam ticket failed verification.");
                Pair("对方的 Steam 验证失效，已终止本次联机。","Steam verification expired. Session ended.");
                Pair("导入单机档","Import save");
                Pair("导入并加入","Import & join");
                Pair("将用此角色创建可在 Steam 单机读取的副本。源档不变，再按一次确认。","Create a Steam solo copy? Original stays intact. Click again to confirm.");
                Pair("尚无婚约","No engagement");
                Pair("尚未完成，或缺少领取权限。","Job unfinished or permission missing.");
                Pair("尚未获得登记许可","Approval required");
                Pair("已允许被撤回的玩家重新接单。","Previous worker allowed again.");
                Pair("已关闭房间。","Room closed.");
                Pair("已切换为仅查看。","View only.");
                Pair("已同意过夜。全员同意后自动结算，开始前可撤回。","Ready to sleep. All must agree. You can still withdraw.");
                Pair("已完成，点击领取奖励","Done · Collect reward");
                Pair("已恢复默认权限。","Default permissions restored.");
                Pair("已提交订单，等待奖励入库。","Job submitted. Checking reward.");
                Pair("已撤单，奖励退回给发布者。","Job canceled. Reward returned to poster.");
                Pair("已撤回过夜同意。","Sleep vote withdrawn.");
                Pair("已放弃，订单重新开放。","Job released. Others can take it.");
                Pair("已有同游婚约，不能同时登记新的对象。","End your current engagement before choosing another partner.");
                Pair("已有角色会自动续玩。首次保存后，单机角色档家中会收到一只访客箱。","Auto-resume if known. Your first solo sync adds a guest chest at home.");
                Pair("已有订单正在核对。","A job is being verified.");
                Pair("已确认上次物品交接。","Last transfer confirmed.");
                Pair("已确认强制过夜。等队友结束当前操作并保存后开始。","Forced sleep confirmed. Waiting for players to finish and save.");
                Pair("已调整多项权限，按 F2 查看「权限」。","Permissions changed. Press F2 to review Access.");
                Pair("已返回标题。","Back at the title.");
                Pair("已退出游戏。","Game closed.");
                Pair("市场已有 24 笔订单，请先处理已有订单。","Board full. Finish one of the 24 jobs first.");
                Pair("市场记录无法打开，已保留原文件","Can't open the job record. Original kept");
                Pair("建筑、地面、栏杆、床和生产设施请由房主放置。","Buildings, floors, fences, beds and machines are host-only.");
                Pair("开房失败","Could not host");
                Pair("强制过夜 · 仅房主","Force sleep");
                Pair("恢复默认","Reset");
                Pair("我的权限    ·    由房主设置","My access   ·   Set by host");
                Pair("房主位置尚未同步。","Host location pending.");
                Pair("房主关闭了房间。","The host closed the room.");
                Pair("房主发起强制过夜，结束当前操作后将自动保存并结算。","Host forced sleep. Finish your action to save and end the day.");
                Pair("房主和访客需要使用不同的 Steam 账号。","Host and guests need separate Steam accounts.");
                Pair("房主尚未允许你放置家具。","Furniture placement needs host approval.");
                Pair("房主尚未开放双方传物。","Host must enable trading for both players.");
                Pair("房主尚未开放查看箱子。","Ask the host for chest access.");
                Pair("房主已断开连接。","Host disconnected.");
                Pair("房主已暂停物品操作。","Host paused item actions.");
                Pair("房主已确认强制过夜","Host forced sleep");
                Pair("房主已请你离开。","The host removed you.");
                Pair("房主未开放「共同采矿与开门」。","Ask the host for mining access.");
                Pair("房主未开放这项农活。","The host hasn't enabled this task.");
                Pair("房主未开放这项操作，见「权限」。","Ask the host for access to this action.");
                Pair("房主未开放这项权限。","Ask the host for permission.");
                Pair("房主正在过场，请稍候。","Host in cutscene. Please wait.");
                Pair("房主正在过夜，请在次日再加入。","Host is sleeping. Join the next day.");
                Pair("房主正忙或双方不在同一场景。","Host busy or in another area.");
                Pair("房主背包未就绪。","Host bag not ready.");
                Pair("房间已开放。请把房间码私发给同行的朋友。","Room open. Share your code privately.");
                Pair("房间已满，最多 4 人。","Room full. Maximum 4 players.");
                Pair("房间码已过期或有误。","Room code expired or invalid.");
                Pair("拾取地上物品","Pick up drops");
                Pair("指向任一项查看说明。普通箱子的权限不会影响每位访客的私人箱子。","Hover for details. Shared chest access never grants access to a private chest.");
                Pair("授权回执无效","Invalid license receipt");
                Pair("接单已撤回。原接单人暂不能抢回，其他人可以接单。","Reopened. The previous worker must wait for approval.");
                Pair("提亲选择已变更，未继续。","Your choice changed. Proposal canceled.");
                Pair("摆放位置有人，请先让开。","Someone is standing here.");
                Pair("撤回 Steam 票据","Cancel Steam ticket");
                Pair("操作太快，请稍候。","Slow down. Try again soon.");
                Pair("操作太快，请稍后再试。","Too fast. Try again shortly.");
                Pair("操作已过期。","Action expired.");
                Pair("操作未完成，请查看 BepInEx 日志。","Action failed. Check the BepInEx log.");
                Pair("放置家具","Place furniture");
                Pair("新建 / 续玩","New / Resume");
                Pair("新角色名字，默认游人","Name (default Traveler)");
                Pair("无法使用该地址或端口，请检查网卡和端口是否被占用。","Address or port in use. Check adapter and port.");
                Pair("无法保存访客身份，请房主检查同游数据。","Cannot save guest ID. Host should check mod data.");
                Pair("无法开始过夜，请稍后再试。","Could not start the night. Try again.");
                Pair("无法接收 Steam 验证结果，暂不能联机。","Cannot receive Steam verification. Multiplayer unavailable.");
                Pair("无法撤回这份接单。","Cannot revoke this assignment.");
                Pair("无法暂存此次传物。","Cannot stage this trade.");
                Pair("无法核对个人物品，已中止加入并保留访客档。","Item check failed. Join canceled. Guest save kept.");
                Pair("无法核对家具尺寸。","Could not verify furniture size.");
                Pair("无法核对角色的婚姻状态。","Can't confirm this character's relationship status.");
                Pair("无法验证 Steam 许可，联机已结束。","Could not verify Steam license. Session ended.");
                Pair("暂时无法拾取。","Can't pick this up yet.");
                Pair("有一份已签收物品等待入袋，请腾出背包空位。","Free a slot for an accepted item.");
                Pair("有人撤回或新访客加入，过夜已暂停。","Sleep paused. Vote changed or a guest joined.");
                Pair("有物品待入袋，请留一个背包空格并确保能保存。","Free a bag slot and wait until you can save.");
                Pair("有角色仍在剧情或操作中，已取消这次过夜。","Player in a cutscene or busy. Sleep canceled.");
                Pair("未完成物品操作。","Item action incomplete.");
                Pair("未找到可用单机档","No solo saves found");
                Pair("未能完成同步，请核对游戏与模组版本。","Sync failed. Check game and mod versions.");
                Pair("未能放置家具。","Could not place furniture.");
                Pair("未能注册 Steam 授权回调","Could not register Steam callback");
                Pair("未进入结算，已取消这次过夜。","Night did not start. Sleep canceled.");
                Pair("本次传物已取消。","Trade canceled.");
                Pair("查看房主的箱子。关闭时，同时收回存入和取出权限。","View shared chests. Turning this off also blocks deposits and withdrawals.");
                Pair("查看箱子","View chests");
                Pair("查看箱子和存取分开授权。请在房主同场时操作。","View, deposit and withdraw are separate. Stay near the host.");
                Pair("核对物品","Checking item");
                Pair("正在尝试重新接入中继，请稍候。","Reconnecting to relay. Please wait.");
                Pair("正在核对上一笔发布。","Checking the previous post.");
                Pair("正在核对上次未完成的物品操作。","Checking a pending item action.");
                Pair("正在核对版本","Checking versions");
                Pair("正在核对物品…","Checking items…");
                Pair("正在筹备亲事","Wedding planned");
                Pair("正在载入访客档","Loading guest save");
                Pair("正在连接中继，请等待接入确认。","Waiting for the relay to confirm access.");
                Pair("正在连接房主","Joining host");
                Pair("正在连接，请稍候。","Connecting. Please wait.");
                Pair("正在验证双方的 Steam 许可","Checking both Steam licenses");
                Pair("此 Steam 客户端的网络接口不可用。","Steam networking is unavailable.");
                Pair("此单已被接走或发布者已撤回你的接单。","Job taken or your assignment was revoked.");
                Pair("每人同时只能接一单，请先完成并领取，或放弃当前订单。","Finish and claim or quit your current job first.");
                Pair("水桶空了，先到水边打水。","Bucket empty. Refill it by the water.");
                Pair("清草、枯木与碎石","Clear debris");
                Pair("游戏或模组版本不一致，请双方更新到同一版本。","Use matching game and mod versions.");
                Pair("物品、场景或权限变化，本次操作已取消。","Item, place or access changed. Canceled.");
                Pair("物品交接已暂停，请检查记录。","Items paused. Check the record.");
                Pair("物品交接记录异常","Item record error");
                Pair("物品交接记录无法读写，本次已暂停地面、家具和箱子的操作。","Cannot read item records. Drops, furniture and chests paused.");
                Pair("物品尚未回收。","Could not collect item.");
                Pair("物品已移动，请走近后再试。","Item moved. Step closer and try again.");
                Pair("物品已被拾取或位置发生变化。","Already picked up or moved.");
                Pair("物品或数量已改变。","Item or amount changed.");
                Pair("物品操作","Item action");
                Pair("物品暂时不可用。","Item unavailable.");
                Pair("特殊物品","Special items");
                Pair("特殊物品由房主处理。","The host handles special items.");
                Pair("男  ›","Male  ›");
                Pair("目标已变化或不符合条件，未扣除物品。","Tile changed or invalid. No items spent.");
                Pair("矿室尚未同步，请稍等。若仍不同步，回矿口重新进入。","Waiting for room sync. Re-enter from the mine entrance if needed.");
                Pair("矿室布局不同，请从矿口重新进入。","Room layouts differ. Re-enter from the mine entrance.");
                Pair("矿点或门已更新，请靠近后再试。","Ore or gate changed. Move closer and retry.");
                Pair("确认全员强制过夜","Confirm sleep");
                Pair("确认复制并加入","Copy & join");
                Pair("离开联机","Leaving multiplayer");
                Pair("离线访客镜像","Offline guest saves");
                Pair("等待大家结束操作并保存","Waiting for everyone to save");
                Pair("等待访客加入","Waiting for a guest");
                Pair("请等农田同步完成后再操作。","Wait for farm sync to finish.");
                Pair("请先离开矿层，结束对话或交易，再返回农场。","Leave the mine and finish dialogue or trades before returning.");
                Pair("箱内物品不足。","Not enough items in the chest.");
                Pair("箱内物品有变化，请重新选择。","Contents changed. Select again.");
                Pair("箱子  ·  房主尚未开放查看","Chest  ·  View access required");
                Pair("箱子内容已变化，请刷新后重新选择。","Contents changed. Refresh and select again.");
                Pair("箱子写入失败。","Chest save failed.");
                Pair("箱子已关闭，请重新靠近后再试。","Chest closed. Move closer and retry.");
                Pair("箱子已移动或尚未准备好。","Chest moved or not ready.");
                Pair("箱子空间不足。","Chest full.");
                Pair("粘贴朋友发来的 TY1 房间码","Paste your friend's TY1 room code");
                Pair("结局剧情与道具","Ending events");
                Pair("结束 Steam 验证","End Steam verification");
                Pair("网络中断。","Connection lost.");
                Pair("网络会话结束。","Session ended.");
                Pair("网络轮询失败","Network poll failed");
                Pair("网络连接超时。","Connection timed out.");
                Pair("耕种与浇水","Farm & water");
                Pair("联机农具和种子请放在常规工具栏使用。","Use tools and seeds from the normal toolbar.");
                Pair("背包已满，请先腾出一格。对方尚未扣除物品。","Free a bag slot. The sender still has the items.");
                Pair("背包格或数量已变化。","Slot or amount changed.");
                Pair("背包里的数量不够了。","Not enough in your bag.");
                Pair("补入房主存档","Add host saves");
                Pair("订单保存失败","Could not save job");
                Pair("订单已锁定，只能由收款人领取。","Only the recipient can claim this reward.");
                Pair("订单暂时无法保存，已暂停市场。","Jobs paused. Could not save the latest change.");
                Pair("订单未保存，未扣除物品。","Job not saved. No items spent.");
                Pair("订单状态已变化，请重新查看。","Job changed. Check the board again.");
                Pair("访客档已进入房间。","Guest save joined the room.");
                Pair("访客档目录不正确，已停止加入。","Wrong guest folder. Join canceled.");
                Pair("访客默认可以一起耕种、清理、采收、传物和下矿。","By default, guests can farm, clear debris, harvest, trade and mine.");
                Pair("该位置不适合放置，或已被占用。","Invalid or occupied space.");
                Pair("该农场的婚约登记文件无法读取。","Can't read this farm's engagement record.");
                Pair("该存档无法读取，请换一个正常的存档。","Cannot read this save. Pick another.");
                Pair("该村民已有婚约，已停止本次登记。","This villager is already engaged.");
                Pair("该物品不能在联机中移动。","Can't move this item in co-op.");
                Pair("该道具无法用于共同耕作。","Can't use that item for shared farm work.");
                Pair("请与房主在同一农场或屋内，等待同步完成。","Join the host at the farm or indoors. Wait for sync.");
                Pair("请与房主在同一场景，空闲时操作。","Wait until free in the host's area.");
                Pair("请两人回到可以行动的状态，站在彼此附近。","Stand close when you can both move.");
                Pair("请从背包选择家具，再选一个可摆放的位置。","Select furniture in your bag and choose a valid spot.");
                Pair("请使用不同且已验证的 Steam 账号，每个账号只能加入一次。","Use different verified Steam accounts. One seat per account.");
                Pair("请先在背包留出空位。","Free a bag slot first.");
                Pair("请先撤回现有接单。","Revoke the assignment first.");
                Pair("请先结束当前操作，再强制过夜。","Finish your current action before forcing sleep.");
                Pair("请先腾出背包空位，在能保存时领取。房主需回到农场。","Free bag space and wait for a safe save with host on farm.");
                Pair("请先进入存档，在能自由走动时开房。","Load a save and host when you can walk.");
                Pair("请先退出本次游玩。","Exit the current game first.");
                Pair("请先选择一个单机档。","Choose a solo save first.");
                Pair("请先重新开放此单。","Reopen this job first.");
                Pair("请在标题页创建访客角色或续玩。","Create or resume a guest at the title.");
                Pair("请在能保存时操作。房主需回到农场。","Wait until saving is safe and the host is at the farm.");
                Pair("请在能自由走动时靠近对方，再确认收下。","Move closer when free, then accept.");
                Pair("请检查这座农场的婚约登记文件，暂时无法提亲。","Check this farm's engagement file before proposing.");
                Pair("请求已过期，没有扣除物品。","Request expired. No items spent.");
                Pair("请用已联网的 Steam 账号启动游戏。","Launch the game with Steam online.");
                Pair("请站到摆放点附近。","Move closer to the spot.");
                Pair("请等上一次物品交接完成。","Wait for the current transfer.");
                Pair("请等待农田同步完成后再试。","Wait for farm sync and try again.");
                Pair("请选一块空地。","Pick a clear space.");
                Pair("请选择本机 IPv4 地址和有效端口。","Choose a local IPv4 address and valid port.");
                Pair("请通过媒人的选人界面确认婚约。","Confirm the match with the matchmaker.");
                Pair("请重新选择箱内物品。","Select the item again.");
                Pair("请靠近房主的木箱、竹编箱或高级木箱。","Approach the host's wood, bamboo or large chest.");
                Pair("请靠近箱子后再试。","Move closer to the chest.");
                Pair("读取同游婚约失败","Could not load engagements");
                Pair("读取所选单机档","Read selected solo save");
                Pair("账号或许可状态已变化，镜像已暂停。请用原账号重新验证。","Account or license changed. Verify again with the original account.");
                Pair("载入时间过长，请重新加入。","Load took too long. Rejoin the room.");
                Pair("载入访客个人进度","Loading guest progress");
                Pair("过夜未开始","Night did not start");
                Pair("过夜结算中…","Ending day…");
                Pair("还没有可导入的单机档，可先新建角色。","No solo saves yet. Create a character instead.");
                Pair("这个方向不可用。","Invalid direction.");
                Pair("这份婚约无法登记，请换一位可选的村民。","Cannot register this match. Choose another villager.");
                Pair("这位村民已收到其他提亲。","Someone else has already proposed to this villager.");
                Pair("这位访客已经在线。","This guest is already online.");
                Pair("这座农场已有相关婚约，请先开房查看「同行」。","An engagement exists here. Host the farm and check Party.");
                Pair("这是私人访客箱，不能作为公共箱打开。","Private guest chest. Shared access does not apply.");
                Pair("这格暂时不能施肥。请在翻土后、播种前试试，肥料未扣除。","Fertilize after tilling, before sowing. Nothing spent.");
                Pair("这类农场操作暂由房主完成。","Only the host can do that here.");
                Pair("这类物品暂由房主处理。","Only the host can handle this.");
                Pair("进入房间","Join room");
                Pair("进入火凰首领室需要房主开放「结局剧情与道具」。","Ask the host to allow endings before entering the Fire Phoenix room.");
                Pair("释放 Steam 回调","Release Steam callback");
                Pair("重复请求已忽略。","Duplicate request ignored.");
                Pair("镜像账号状态已变化","Mirror account changed");
                Pair("镜像载入核对失败，已保留原存档。","Mirror check failed. Original save kept.");
                Pair("队友已经离开。","Player has left.");
                Pair("队友离线，此次传物已取消。","Player offline. Trade canceled.");
                Pair("需房主开放「传物与市场」。","Ask the host for Trade & market.");
                Pair("需要传物与市场权限，以及对应的农事权限。","You need trade and relevant farm permissions.");
                Pair("需要有效的 Steam 账号。","A valid Steam account is required.");
                Pair("需要这一层的耀石才能开门。","You need a light stone from this floor.");
                Pair("靠近房主的地面物品再拾取。","Move closer to the host's drops.");
                Pair("首次从零开始，退房时建立自己的单机档。重返同一农场会续玩原角色。","Start fresh. Leaving creates a solo save. Revisit this farm to resume.");
                Pair("首次导入会建立独立同游角色档，原档不动。退房后可在 Steam 单机继续读副本。","Import creates a guest copy. Play that copy in Steam after leaving. Original stays intact.");
                Pair("验证超时，请确认双方的 Steam 在线。","Verification timed out. Check Steam on both PCs.");
                Pair("，奖励已托管。",". Reward held.");
                Pair("，已另存农场。",". New farm save created.");
                Pair("，按 F2 查看。",". Press F2.");
                Pair("，由房主保存农场。",". Host saves the farm.");
                Pair("，等待对方入袋。",". Waiting for delivery.");
                // Job summaries are assembled on the host. Match complete built-in
                // messages, including punctuation used by earlier 0.7 clients.
                foreach(var work in new[]{("翻土","Till"),("播种","Sow"),("浇水","Water"),("采收","Harvest")})
                foreach(int count in new[]{4,8,16,32,64}){
                    string zh=work.Item1+" "+count+" 格",en=work.Item2+" "+count+" plots";
                    Pair("已发布"+zh+"，奖励已托管。","Posted "+en+". Reward held.");
                    var acceptZh="已接单。到房主农场"+zh+"。";
                    var acceptEn="Accepted. On the host's farm, "+en+".";
                    Pair(acceptZh,acceptEn);
                    items["Accepted. On the host's farm, "+en+"。"]=T(acceptZh,acceptEn);
                }
                return items;
            }
        }
        // Only built-in status channels reach Remote. Keep names and the game's
        // localized item labels untouched. Never search/replace in player chat.
        internal static string Remote(string message){
            if(string.IsNullOrEmpty(message))return message;
            if(Notices.Other.TryGetValue(message,out var value))return value;
            const string joined=" joined the village.",left=" left the village.";
            const string came=" 来到村里。",went=" 离开了村子。";
            string enter=T(joined,came),exit=T(left,went);
            if(message.Length>enter.Length&&message.EndsWith(enter,StringComparison.Ordinal))
                return message.Substring(0,message.Length-enter.Length)+T(came,joined);
            if(message.Length>exit.Length&&message.EndsWith(exit,StringComparison.Ordinal))
                return message.Substring(0,message.Length-exit.Length)+T(went,left);
            if(message.EndsWith("。",StringComparison.Ordinal)||message.EndsWith(".",StringComparison.Ordinal)){
                var split=message.LastIndexOf(" × ",StringComparison.Ordinal);
                if(split>0&&split+4<message.Length&&int.TryParse(message.Substring(split+3,message.Length-split-4),out int amount)&&amount>0){
                    string prefix=message.StartsWith("已退回 ",StringComparison.Ordinal)?"已退回 ":
                        message.StartsWith("Refunded ",StringComparison.Ordinal)?"Refunded ":
                        message.StartsWith("领取成功 ",StringComparison.Ordinal)?"领取成功 ":
                        message.StartsWith("Claimed ",StringComparison.Ordinal)?"Claimed ":null;
                    if(prefix!=null&&prefix.Length<split){
                        string intro=prefix=="已退回 "||prefix=="Refunded "?T("已退回 ","Refunded "):T("领取成功 ","Claimed ");
                        return intro+message.Substring(prefix.Length,message.Length-prefix.Length-1)+T("。",".");
                    }
                }
            }
            return message;
        }
#endif
    }
}
