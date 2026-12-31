# Halcyon Days at Taoyuan · Multiplayer Mod

**桃源同游**　/　[中文指南](#中文指南)　·　[English guide](#english-guide)　·　[Releases](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/tag/v0.7.3.2)

一起照料农场、到市场换材料，或在矿口组队挑战首领。  
Farm together, barter supplies and team up for a trip into the mines.

**v0.7.3.2 · Test build**　|　Windows x64　|　2–4 players　|　Steam build `25930170` (v1.1.4)

| 下载 · Download | 内容 · Contents |
| --- | --- |
| **[中文客户端 ZIP](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/download/v0.7.3.2/Halcyon-Days-at-Taoyuan-Multiplayer-Mod-v0.7.3.2-Test-Build-Chinese.zip)** | 中文启动器、联机菜单和快速开始指南 |
| **[English client ZIP](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/download/v0.7.3.2/Halcyon-Days-at-Taoyuan-Multiplayer-Mod-v0.7.3.2-Test-Build-English.zip)** | English launcher, co-op menus and quick-start guide |
| [使用风险与免责声明 · Disclaimer](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/download/v0.7.3.2/Halcyon-Days-at-Taoyuan-Multiplayer-Mod-v0.7.3.2-Disclaimer-Chinese-and-English.html) | 中文 / English |
| [本版更新及测试记录](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/download/v0.7.3.2/Halcyon-Days-at-Taoyuan-Multiplayer-Mod-v0.7.3.2-Release-Notes-and-Test-Report-Chinese.html) | 52 项问题记录、测试结果及验证范围，中文 HTML |

> [!WARNING]
> **测试版有存档风险。** 首次体验请使用测试档。先退出游戏，分别备份整个 `jtnxrzlm` 和 `TaoyuanTogether_Data` 文件夹。  
> **Test builds can damage saves.** Exit the game and back up both folders above before playing or upgrading. Start with a test save.

## 中文指南

这是《桃源村日志》的非官方联机模组。每位玩家都需要自己的 [Steam 正版游戏](https://store.steampowered.com/app/2678830/) 和独立账号。房主和访客使用相同的模组版本，中英文包可以同房游玩。

1. **下载并解压。** 在上表选择一种语言的客户端。完整解压到游戏目录以外的可写文件夹，首次运行预留至少 2.5 GB。GitHub 的「Code → Download ZIP」只提供源码。
2. **启动。** 登录 Steam，运行 `TaoyuanTogether.exe`，点击「启动同游」。若找不到游戏，选择原版 `-X-.exe`。等到标题页出现 F2 提示。
3. **房主开房。** 完成开场并正常保存一次。在农场按 **F2 → Steam 联机 → 备份存档并开房**，将房间码私发给朋友。
4. **访客加入。** 在标题页按 **F2**，粘贴房间码。新角色从零开始。首次导入旧档时会建立单独的同游角色副本，之后在 Steam 中请读这份副本。
5. **安全退出。** 访客先退房，房主确认保存后再关房。等游戏完全退出再切回 Steam，避免同时读写同一份存档。

**升级与旧档。** 保留原目录中的 `TYCoopRuntime`、`TaoyuanTogether_Data` 和自定义的 `同游位置.txt`。本版补齐部分旧角色缺失的 `FarmToolRack0` 记录。若旧档卡在加载画面，先读[恢复说明](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/download/v0.7.3.2/Halcyon-Days-at-Taoyuan-Multiplayer-Mod-v0.7.3.2-Release-Notes-and-Test-Report-Chinese.html)。高版本游戏保存的档仍需要匹配的游戏版本。

**访客箱保护。** 联机在独立副本运行。首次启动可以选择是否安装保护组件。确认后会向 Steam 游戏目录添加 `winhttp.dll`、`doorstop_config.ini` 和 `TaoyuanChestGuard` 文件夹。之后直接从 Steam 启动也会加载保护。退出游戏后可在启动器「箱子保护」中卸载。

## English guide

This unofficial mod requires a [licensed Steam copy](https://store.steampowered.com/app/2678830/) of the game on a separate account for each player. Everyone must use the same mod version. Both client languages work in the same room. The game keeps its own language setting.

1. **Download one client ZIP** from the table above. Extract it outside the game folder to a writable location with at least 2.5 GB free. GitHub's **Code → Download ZIP** contains source files only.
2. **Start Steam**, run `TaoyuanTogether.exe` and select **Play Together**. If prompted, browse to the original `-X-.exe`. Wait for the F2 prompt.
3. **Host** after finishing the opening sequence and saving once. Press **F2** on the farm, open the Steam multiplayer menu and create a room. Share the room code privately.
4. **Join** from the title screen with **F2** and the room code. Create a fresh character or import a save on your first visit. Importing creates a separate co-op character. Use that copy when returning to Steam.
5. **Finish saving** before switching clients. Let guests leave first and save the farm before closing the room. Never open the same save in both clients at once.

**Upgrading.** Keep `TYCoopRuntime`, `TaoyuanTogether_Data` and any custom `同游位置.txt` in the original launcher folder. This version restores missing tool-rack records in some linked saves. It cannot downgrade a save from a newer game version.

**Optional Steam chest guard.** Co-op runs from a separate copy. If you accept the installation prompt, the launcher adds `winhttp.dll`, `doorstop_config.ini` and the `TaoyuanChestGuard` folder to the Steam game directory. The guard then loads on normal Steam launches. Close the game to remove it through **Chest guard** in the launcher.

## 快捷键 · Controls

| 键位 · Key | 功能 | Action |
| --- | --- | --- |
| F1 / T / Enter | 聊天、表情和喊话 | Chat, emotes and quick messages |
| F2 | 同游面板、权限和市场 | Co-op panel, permissions and market |
| F3 / M | 标记当前位置 / 查看队友 | Ping your location / find teammates |
| G | 靠近物品后拾取或开箱 | Pick up a nearby item or open a chest |
| F5 | 仅在住宅室内打开私人访客箱 | Access your private chest inside the farmhouse |

## 反馈与源码 · Feedback and source

[反馈问题 · Report an issue](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/issues)　·　[联系作者 · Email](mailto:luomou12138@Gmail.com)

请注明版本、房主或访客、地图及复现步骤。不要公开存档、账号信息、房间码或 `player.id`。  
Include the version, host or guest role, map and steps to reproduce. Remove account details, private paths, room codes and player IDs. Keep save files private.

作者与朋友参与试玩和修订。启动器由 AI 编写，测试也使用了 AI 辅助检查。  
The author and friends playtested and revised this mod. AI wrote the launcher and assisted with testing.

[中文构建说明](源码说明.md) · [Build guide](BUILD.md) · [原始源码包 · Source archive](https://github.com/luomou12138-gif/Halcyon-Days-at-Taoyuan-Multiplayer-Mod/releases/download/v0.7.3.2/Halcyon-Days-at-Taoyuan-Multiplayer-Mod-v0.7.3.2-Source-Code-Chinese-and-English.zip) · [Third-party notices](THIRD-PARTY.txt)
