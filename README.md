# ⚠️ 已停止维护（2026-12-06）

0.34 官方已实装「水晶兑换界面已兑换条目对勾」，本 Mod 功能被官方覆盖，已从 GitHub / 蓝奏云 / pvzhe 各渠道删除（pvzhe 作品下架），不再提供下载。本仓库仅作归档。

---

#兑换对勾（ExchangeCheckmark）

在水晶兑换界面里，给**已经兑换过**的植物卡 /植物皮肤加一个黄色对勾 √，
样式与「试玩关卡界面已通过」的标识**完全一致**（同一张贴图、同样的缩放与偏移）。

- mod id：`exchangecheckmark`　name：`兑换对勾`　version：`1.0.0`　author：`apples1949`
- 程序集身份：`JTYExchangeCheckmark`（包内固定路径 `Runtime/ModAssembly.dll`）
- 入口类型：`ExchangeCheckmarkEntry`
- 实现基线：`mods/ShovelPosition/`的最小托管插件骨架（`IXWModRuntimeEntry` + `process_frame`轮询）
- 依据：`unpack/` =0.33.0.0源码（逐条给文件+行号，见下）

##功能

| 功能 | 说明 |
|---|---|
|植物页 √ | 水晶兑换界面的**植物**页面里，每张「已兑换」的植物卡右下角显示黄色对勾 √ |
|植物皮肤页 √ | 切到**植物皮肤**页面后，已兑换的皮肤图标右下角同样显示 √ |
|未兑换不显示 | 没兑换的条目不显示任何标记；兑换按钮、价格、水晶余额等原版 UI一律不动 |
|刷新时机全覆盖 | 进入界面 /植物↔皮肤切页 /切换选中条目 /刚兑换成功 /关掉图鉴返回 /再次打开 —— √状态最迟2帧内跟上 |
| 幂等 | 每个条目下只挂一个 √节点（`ModExchangeCheck`），重复刷新只是改 `Visible`，不会重复叠加 |
|总开关 | `showMark`：关掉 =全部 √隐藏（只改 `Visible`，重新打开立刻恢复） |
|只读存档 | **只调 `GameSaveManager`的读接口**：不 `Set*Value`、不 `Save()`、不改存档结构、不碰 `%APPDATA%` |
|诊断日志 | `enableLog`：打开后 `godot.log`打 `[ExchangeMark] …` |

##游戏侧证据（全部实查 `unpack/` =0.33.0.0）

###1. 水晶兑换界面是哪个

| 事实 | 证据 |
|---|---|
|对话框类 `OnlineLevelExchange : DialogBoxBase` | `unpack/Prefab/GUI/DialogBox/OnlineLevelExchange/OnlineLevelExchange.cs:6` |
|注册名 `"OnlineLevelExchange"` | `unpack/Core/DialogManager/DialogManager.cs:44`（同表 `:35` TryLevel、`:36` StarExchange、`:34` Shop） |
|谁打开它：关卡制作 →在线关卡 | `unpack/Prefab/GUI/LevelEditor/OnlineLevel/LevelEditorOnlineLevel.cs:560` |
|**同一个界面两种页面** | `:30` `currentMode="Plant"`；`:213-221` `SwitchModeButtonPressed()`在 `Plant`/`Custom`间切 |
|两个页面按钮贴图 | `:36-38`：`OnlineLevelExchangeSelectPlant.png` / `OnlineLevelExchangeSelectCustom.png` |
|→**`OnlineLevelExchangeSelectCustom.png`（169×79）图上写的就是「植物皮肤」** | 逐像素查看该 PNG 已确认 |
|配置数据 | `res://Asset/Config/OnlineLevelExchange/OnlineLevelExchangeResource.json`（`:34`加载）——`Exchange`数组共58条：`Packet`（植物）48条 + `Feature`（皮肤）10条 |

###2. 页面条目是怎么长出来的

`OnlineLevelExchange.cs:129-174 Setup()`：

1. `:131-134`清空 `dragMenu`的子节点；
2. `:135-145`按 `currentMode`过滤配置：`Plant`→`Type=="Packet"`；否则 `Type=="Feature"`；**先 `filteredExchangeList.Add`**；
3. 再逐个 `AddChild` 进 `%DragMenu`：
 - `Packet`（植物）：新建 `TowerDefenseInGamePacketShow` + `Init(packetConfig)`（`:164-170`）；
 - `Feature`（皮肤）：空 `Control` +80×80 `TextureRect`（贴图取条目的 `"Texture"` uid，`Position=(-40,-40)`）（`:151-159`）；
4. ⇒**第 i个子节点 ↔ `filteredExchangeList[i]`**（顺序一致，这是本 Mod做对应关系的唯一依据）。
5. `:172-173` `SetPos(0)` + 延迟 `RefreshExchangeState()`。

容器 `%DragMenu`：`unpack/Prefab/GUI/DialogBox/OnlineLevelExchange/OnlineLevelExchange.tscn:95`；
类 `unpack/Prefab/GUI/DragMenu/DragMenu.cs:5`（`currentIndex`:19-33，`CurrentIndexChanged`:51，选中卡片会移动/缩放）。

###3. 「已兑换」记录存在哪、怎么判（宿主原判据，本 Mod原样复用）

`OnlineLevelExchange.cs:84-122 RefreshExchangeState()`：

| 类型 | 判据 | 证据 |
|---|---|---|
|植物（`Packet`） | `GameSaveManager.Instance.GetTowerDefensePacketValue(key)["Unlock"] == true` | `:110` |
|皮肤（`Feature`） | `GameSaveManager.Instance.GetFeatureValue(key) >0` | `:97` |
|水晶余额 | `GetKeyValue("CrystalNum")` | `:121`（默认值 `Asset/Config/Save/KeyInit.json:22` = `-1`，走 `RefreshCrystalNum()`） |

读接口定义：`unpack/Core/GameSaveManager/GameSaveManager.cs:977`（Packet）/`:1028`（Feature）/`:1134`（Key）。
存档本体是 `Csharp/save.res`——本 Mod**只读**，全程没有 `Save()`调用。
（注：`GetTowerDefensePacketValue`在 key缺失时会往**内存**补默认值，`:984-988`，不落盘；宿主页面每次刷新本来就在调它。）

###4. 「试玩关卡已通过」的 √是怎么画的（本 Mod的样式来源）

| 事实 | 证据 |
|---|---|
|贴图 `DebuffFinish.png`（41×50，黄色描边对勾） | `unpack/Asset/Texture/GUI/General/Special/DebuffFinish.png`，uid见同名 `.import:5` = `uid://dpm2kwh72n3p4` |
| `TryLevel`里加载它 | `unpack/Prefab/GUI/DialogBox/TryLevel/TryLevel.cs:36` `GD.Load<Texture2D>("uid://dpm2kwh72n3p4")` |
|判据（关卡 `Finish >0`） | `TryLevel.cs:163-165` |
|画法：`Sprite2D`，名 `FinishMarker`，`Scale=0.5`，`Position=(40,25)`，挂在卡片节点下 | `TryLevel.cs:170-183` |
|旁证：星星兑换页「已兑换」也用同一张贴图 | `StarExchangeItem.cs:15/27/42/54`；`StarExchangeItem.tscn:66-74`（`offset 32,18,73,68`、`visible=false`） |

##实现要点

- **定位界面**：`DialogManager.Instance`（`DialogManager.cs:74`）→子节点 `DialogLayer`（`DialogManager.tscn:8`）→找 `OnlineLevelExchange`实例。
 对话框第一次被打开前不存在 ⇒每帧轮询（只查一个图层下的少量子节点，开销可忽略）。
- **只在该界面可见时干活**：`IsVisibleInTree()`；且每 `2`帧刷新一次，另在「实例变了 /条目数变了 /选中索引变了 /页面模式变了」时立即刷新。
- **切页那一帧**新旧条目会共存（`Setup()` 只 `QueueFree`旧节点）⇒统计条目时用 `IsQueuedForDeletion()`过滤，避免错位打勾。
- **√节点**：`Sprite2D`、`Name="ModExchangeCheck"`、贴图 `uid://dpm2kwh72n3p4`、
 `Scale=0.5`；
 -植物卡（与试玩卡**同一个类** `TowerDefenseInGamePacketShow`）⇒ `Position=(40,25)`，与 `TryLevel`逐字一致；
 -皮肤条目（80×80图标）⇒ `Position=(24,16)`，落在图标右下角内、不压住图标主体。
- **无残留**：√是宿主条目节点的子节点 ⇒切场景 `DialogManager.Clear()`（`DialogManager.cs:170`）销毁对话框时一起回收；
 Mod卸载时 `Shutdown()` 还会主动 `QueueFree` 自己加的 √。

##构建与产物

```bash
#编译（串行锁；多 Agent并行时的唯一安全入口）
python mods/_build_locked.py ExchangeCheckmark
#打包（不吃 --install，不装机）
python mods/ExchangeCheckmark/build_pmod.py
#离线校验（FAIL必须 =0）
python pvz-hybrid-mod-skills/tools/pmod-toolchain/verify_pmod.py mods/ExchangeCheckmark/dist/ExchangeCheckmark.pmod
```

- 产物：`mods/ExchangeCheckmark/dist/ExchangeCheckmark.pmod`（7810字节）
- 包内：`mod.json` + `Runtime/ModAssembly.dll`（12288字节，md5 `205decadc173b737e6f7e9480371b24a`）
- 编译引用：`data_PlantsVsZombies_windows_x86_64\`（0.33基线；`PlantsVsZombies.dll` md5 `fa4212833c273996e2151036d9b8ffd5`，`GodotSharp 4.7.0.0`）

##目录结构

```
mods/ExchangeCheckmark/
├─ mod.json                     # schemaVersion2；id/name/version/author；settings（showMark / enableLog / 关于）
├─ runtime_src/
│  ├─ ExchangeCheckmark.csproj  # net9.0；AssemblyName=JTYExchangeCheckmark；引用 GodotSharp+PlantsVsZombies（Private=false）
│  └─ ExchangeCheckmarkEntry.cs # 入口：IXWModRuntimeEntry（Initialize/OnAllModsLoaded/Shutdown）+每帧刷新
├─ build_and_install.py         # 编译（照抄 ShovelPosition：taskkill/环境重定向/GodotRefDir）
├─ build_pmod.py                # 打包 +四条护栏（mod.json在根、Runtime只许DLL、resources一致、DLL新鲜）
├─ Runtime/ModAssembly.dll      # 打包用（build_pmod.py会按最新产物覆盖并核对 md5）
├─ dist/ExchangeCheckmark.pmod  # 交付产物（不装机）
├─ README.md                    # 本文件
└─ 方案报告-兑换对勾.md          # 方案与证据汇总
```

##未验证项（务必看）

本 Mod**未在游戏内实机运行**（按任务约束：不 `--install`、不启动游戏、不写存档）。已完成的验证：

- ✅ 编译 RC=0（0警告 0错误，dotnet build）
- ✅ `verify_pmod.py` **FAIL=0**（ok=9 warn=0）
- ✅ 产物 DLL 特征串核对：`ExchangeCheckmarkEntry` / `ModExchangeCheck` / `uid://dpm2kwh72n3p4` /
 `OnlineLevelExchange` / `filteredExchangeList` / `showMark` / `enableLog` /
 `GetTowerDefensePacketValue` / `GetFeatureValue` / `DialogLayer` / `process_frame` / `DragMenu` / `currentMode`
- ✅ DLL程序集引用：`PlantsVsZombies 1.0.0.0`、`GodotSharp 4.7.0.0`

**未验证**：√在游戏内的实际视觉位置/大小是否与「试玩关卡已通过」观感一致（需实机看一眼）；
皮肤页 80×80图标上的 `(24,16)` 偏移为按图标几何推算，实机可能要微调 1–2 px。
