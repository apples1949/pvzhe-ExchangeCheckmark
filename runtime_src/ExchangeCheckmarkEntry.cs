using System;
using System.Collections.Generic;
using Godot;
using PVZHE.ModEditor.ModSystem;

/// <summary>
/// 「兑换对勾」Mod——托管运行时入口。
///
/// ──需求 ────────────────────────────────────────────────────────────────
///在水晶兑换界面里，给**已经兑换过**的植物卡 /植物皮肤加一个黄色对勾 √，
///样式参考「试玩关卡界面已通过」的标识。
///
/// ──游戏侧依据（全部实查0.33源码 unpack/，给文件+行号）──────────────────
/// ·水晶兑换界面就是 `OnlineLevelExchange`对话框：
/// `Prefab/GUI/DialogBox/OnlineLevelExchange/OnlineLevelExchange.cs:6`
/// （注册名 `"OnlineLevelExchange"`：`Core/DialogManager/DialogManager.cs:44`）
/// ·它一个界面两种页面，由右上角按钮切换：
/// `:30` `currentMode = "Plant"`；`:213-221` `SwitchModeButtonPressed()`在 Plant / Custom间切；
/// `:36-38`两张按钮贴图，其中 `OnlineLevelExchangeSelectCustom.png`图上写的是**「植物皮肤」**
/// ⇒ Custom模式 =植物皮肤页，Plant模式 =植物页。
/// ·页面条目：`:129-174 Setup()`按配置 `Asset/Config/OnlineLevelExchange/OnlineLevelExchangeResource.json`
///过滤构建，入 `%DragMenu`；**条目顺序 = `filteredExchangeList`的顺序**（`:145`、`:152`/`:168`）。
/// `Packet`（植物）的条目节点是 `TowerDefenseInGamePacketShow`（`:164-170`），
/// `Feature`（皮肤）的条目节点是空 `Control` +80×80 `TextureRect`（`:151-159`）。
/// ·宿主自己的「已兑换」判据（本 Mod**原样复用**，不另造）：
/// `:84-122 RefreshExchangeState()`：
/// Packet → `GameSaveManager.Instance.GetTowerDefensePacketValue(key)["Unlock"]`（`:110`）
/// Feature → `GameSaveManager.Instance.GetFeatureValue(key) >0`（`:97`）
/// ·「试玩关卡已通过」的 √（`Prefab/GUI/DialogBox/TryLevel/TryLevel.cs:170-183`）：
/// `Sprite2D`，Name="FinishMarker"，Texture=`uid://dpm2kwh72n3p4`
/// （= `Asset/Texture/GUI/General/Special/DebuffFinish.png`，41×50黄色对勾），
/// `Scale =0.5`、`Position = (40,25)`，挂在卡片节点下 ⇒本 Mod照抄同一组数值。
///
/// ──安全约束 ────────────────────────────────────────────────────────────
///只调 `GameSaveManager`的**读**接口：不 `SetXxxValue`、不 `Save()`、不改存档结构；
///不碰 `%APPDATA%`；不写任何共享文件。√只是宿主对话框节点的子节点，
///对话框被 `DialogManager.Clear()`（`DialogManager.cs:170`，切场景时）销毁时一起回收，无残留。
/// </summary>
public sealed class ExchangeCheckmarkEntry : IXWModRuntimeEntry
{
	// ================================================================常量

	/// <summary>与 mod.json的 `name`逐字一致。</summary>
	private const string ModName = "兑换对勾";

	private const string LogPrefix = "[ExchangeMark] ";

	// ──配置键（与 mod.json的 settings[].key一一对应）──
	private const string KShowMark = "showMark";
	private const string KEnableLog = "enableLog";

	/// <summary>「试玩关卡已通过」用的那张对勾贴图（`TryLevel.cs:36`）。</summary>
	private const string FinishTextureUid = "uid://dpm2kwh72n3p4";

	/// <summary>√节点名（挂在每个条目节点下，便于幂等查找 /卸载清理）。</summary>
	private const string MarkerName = "ModExchangeCheck";

	/// <summary>植物卡（TowerDefenseInGamePacketShow）上的√偏移 ——与 `TryLevel.cs:179`一致。</summary>
	private static readonly Vector2 PacketMarkerPos = new Vector2(40f,25f);

	/// <summary>皮肤条目（80×80图标，贴图居中于 (-40,-40)~(40,40)）上的√偏移 ——落在图标右下角内。</summary>
	private static readonly Vector2 SkinMarkerPos = new Vector2(24f,16f);

	/// <summary>√缩放 ——与 `TryLevel.cs:178`的 `Vector2.One *0.5f`一致。</summary>
	private const float MarkerScale =0.5f;

	/// <summary>每 N帧刷新一次（对勾状态变化在1~2帧内跟上，肉眼无感；把逐帧开销压到可忽略）。</summary>
	private const int RefreshStride =2;

	// ================================================================运行状态

	private XWModRuntimeContext _context;
	private SceneTree _tree;
	private Callable _tickCallable;
	private bool _started;
	private bool _settingsSubscribed;
	private long _frame;

	/// <summary>对勾总开关（配置项 showMark）。</summary>
	private bool _show = true;

	/// <summary>诊断日志开关（配置项 enableLog）。</summary>
	private bool _log;

	/// <summary>对勾贴图（懒加载一次）。</summary>
	private Texture2D _texture;
	private bool _textureResolved;
	private bool _textureWarned;

	/// <summary>最近一次处理的对话框实例 id +条目数 +选中索引，用于跳过无变化的刷新。</summary>
	private ulong _lastDialogId;
	private int _lastItemCount = -1;
	private int _lastIndex = -1;
	private string _lastMode = "";

	// ================================================================生命周期

	public void Initialize(XWModRuntimeContext context)
	{
		try
		{
			_context = context;
			ReloadSettings();
			Info("初始化完成；PackageRoot=" + ((context == null) ? "<null>" : context.PackageRoot)
				+ "；showMark=" + _show + "。");
		}
		catch (Exception ex)
		{
			SafeWarn("Initialize异常（已吞）：" + ex.Message);
		}
	}

	public void OnAllModsLoaded()
	{
		try
		{
			if (_started) { return; }
			_tree = Engine.GetMainLoop() as SceneTree;
			if (_tree == null)
			{
				SafeWarn("拿不到 SceneTree，本 Mod不会生效（游戏其余部分不受影响）。");
				return;
			}
			_tickCallable = Callable.From(new Action(OnFrame));
			_tree.Connect("process_frame", _tickCallable);
			_started = true;
			try
			{
				if (_context?.Settings != null && !_settingsSubscribed)
				{
					_context.Settings.Changed += OnSettingsChanged;
					_settingsSubscribed = true;
				}
			}
			catch { }
			// ★不受 enableLog门控：每次启动打1行，用来确认"包真的加载且入口跑起来了"。
			try
			{
				GD.Print(LogPrefix + "v1.0.0 ready（兑换对勾；showMark=" + (_show ? "on" : "off")
					+ "，enableLog=" + (_log ? "on" : "off") + "）");
			}
			catch { }
		}
		catch (Exception ex)
		{
			SafeWarn("OnAllModsLoaded异常（已吞）：" + ex.Message);
		}
	}

	public void Shutdown()
	{
		try
		{
			try
			{
				if (_context?.Settings != null && _settingsSubscribed) { _context.Settings.Changed -= OnSettingsChanged; }
			}
			catch { }
			_settingsSubscribed = false;
			//卸载前把自己加的√清掉，避免残留空节点（对话框本身归宿主管）
			try { RemoveAllMarkers(); } catch { }
			if (_started && _tree != null && GodotObject.IsInstanceValid(_tree))
			{
				_tree.Disconnect("process_frame", _tickCallable);
			}
		}
		catch (Exception ex)
		{
			SafeWarn("Shutdown异常（已吞）：" + ex.Message);
		}
		finally
		{
			_started = false;
			_lastDialogId =0UL;
			_lastItemCount = -1;
			_lastIndex = -1;
			_lastMode = "";
		}
	}

	// ================================================================配置读取

	private void ReloadSettings()
	{
		try
		{
			_show = ReadBool(KShowMark, true);
			_log = ReadBool(KEnableLog, false);
		}
		catch { }
	}

	private void OnSettingsChanged(IReadOnlyList<string> keys)
	{
		try
		{
			ReloadSettings();
			//配置一变就强制下一帧重算（清掉"无变化就跳过"的缓存）
			_lastDialogId =0UL;
			_lastItemCount = -1;
			_lastIndex = -1;
			_lastMode = "";
			Info("配置已刷新：显示已兑换对勾=" + (_show ? "开" : "关") + "。");
		}
		catch { }
	}

	/// <summary>读 bool（兼容 bool / "true" / JsonElement；取不到用默认值）。</summary>
	private bool ReadBool(string key, bool def)
	{
		try
		{
			if (_context?.Settings == null) { return def; }
			object v = _context.Settings.Get<object>(key);
			if (v is bool b) { return b; }
			if (v is string s && bool.TryParse(s, out bool sb)) { return sb; }
			if (v is System.Text.Json.JsonElement je)
			{
				if (je.ValueKind == System.Text.Json.JsonValueKind.True) { return true; }
				if (je.ValueKind == System.Text.Json.JsonValueKind.False) { return false; }
			}
		}
		catch { }
		return def;
	}

	// ================================================================每帧驱动

	private void OnFrame()
	{
		try
		{
			_frame++;
			if (!_show)
			{
				//关掉开关：把可能已经加上的√收起来（只改 Visible，不删节点，重新打开即恢复）
				if (_lastDialogId !=0UL) { HideAllMarkers(); }
				return;
			}
			OnlineLevelExchange dialog = FindExchangeDialog();
			if (dialog == null)
			{
				_lastDialogId =0UL;
				_lastItemCount = -1;
				_lastIndex = -1;
				_lastMode = "";
				return;
			}
			//未显示的对话框不做任何事（PreparedDialog默认隐藏常驻）
			if (!dialog.IsVisibleInTree())
			{
				return;
			}
			int itemCount = CountLiveItems(dialog);
			int index = ReadCurrentIndex(dialog);
			string mode = SafeStr(dialog.currentMode);
			bool changed = dialog.GetInstanceId() != _lastDialogId
				|| itemCount != _lastItemCount
				|| index != _lastIndex
				|| mode != _lastMode;
			if (!changed && (_frame % RefreshStride) !=0) { return; }
			ApplyAll(dialog, changeDetected: changed);
			_lastDialogId = dialog.GetInstanceId();
			_lastItemCount = itemCount;
			_lastIndex = index;
			_lastMode = mode;
		}
		catch (Exception ex)
		{
			SafeWarn("OnFrame异常（已吞）：" + ex.Message);
		}
	}

	// ================================================================定位宿主界面

	/// <summary>
	///从 `DialogManager.Instance`的 `DialogLayer`子节点里找水晶兑换对话框。
	///（`DialogManager.cs:74` Instance；`DialogManager.tscn:8`节点名 `DialogLayer`）
	/// </summary>
	private static OnlineLevelExchange FindExchangeDialog()
	{
		DialogManager dm = DialogManager.Instance;
		if (dm == null || !GodotObject.IsInstanceValid(dm)) { return null; }
		Node layer = dm.GetNodeOrNull("DialogLayer");
		if (layer == null || !GodotObject.IsInstanceValid(layer)) { return null; }
		foreach (Node child in layer.GetChildren())
		{
			if (child is OnlineLevelExchange dialog && GodotObject.IsInstanceValid(dialog))
			{
				return dialog;
			}
		}
		return null;
	}

	private static Node FindDragMenu(OnlineLevelExchange dialog)
	{
		if (dialog == null) { return null; }
		Node node = dialog.GetNodeOrNull("%DragMenu") ?? dialog.GetNodeOrNull("DragMenu");
		return node;
	}

	/// <summary>当前有效条目数（排除已被 QueueFree的旧条目 ——切页那一帧新旧会共存）。</summary>
	private static int CountLiveItems(OnlineLevelExchange dialog)
	{
		Node dragMenu = FindDragMenu(dialog);
		if (dragMenu == null) { return 0; }
		int n =0;
		foreach (Node child in dragMenu.GetChildren())
		{
			if (child == null || !GodotObject.IsInstanceValid(child)) { continue; }
			if (child.IsQueuedForDeletion()) { continue; }
			n++;
		}
		return n;
	}

	private static int ReadCurrentIndex(OnlineLevelExchange dialog)
	{
		Node dragMenu = FindDragMenu(dialog);
		if (dragMenu is DragMenu dm) { return dm.currentIndex; }
		return 0;
	}

	// ================================================================应用对勾

	private void ApplyAll(OnlineLevelExchange dialog, bool changeDetected)
	{
		Node dragMenu = FindDragMenu(dialog);
		if (dragMenu == null) { return; }
		List<Godot.Collections.Dictionary> list = dialog.filteredExchangeList;
		if (list == null || list.Count ==0) { return; }

		Texture2D tex = ResolveTexture();
		if (tex == null) { return; }

		List<Node> items = new List<Node>();
		foreach (Node child in dragMenu.GetChildren())
		{
			if (child == null || !GodotObject.IsInstanceValid(child)) { continue; }
			if (child.IsQueuedForDeletion()) { continue; }
			items.Add(child);
		}

		int n = Math.Min(items.Count, list.Count);
		for (int i =0; i < n; i++)
		{
			Godot.Collections.Dictionary entry = list[i];
			string type = SafeStr(entry.GetValueOrDefault("Type", "Packet").AsString());
			string key = SafeStr(entry.GetValueOrDefault("Key", "").AsString());
			bool unlocked = IsExchanged(type, key);
			ApplyOne(items[i], type, unlocked, tex);
		}
		if (changeDetected || _log)
		{
			Info("刷新完成：" + n + "条（mode=" + SafeStr(dialog.currentMode) + "）。");
		}
	}

	/// <summary>
	///宿主自身的「已兑换」判据（`OnlineLevelExchange.cs:97`与 `:110`）——**只读**。
	/// </summary>
	private static bool IsExchanged(string type, string key)
	{
		if (string.IsNullOrEmpty(key)) { return false; }
		try
		{
			if (type == "Feature")
			{
				return GameSaveManager.Instance.GetFeatureValue(key) >0;
			}
			//Packet（含未知类型兜底，与宿主 :92的默认值 "Packet"一致）
			Godot.Collections.Dictionary packetValue = GameSaveManager.Instance.GetTowerDefensePacketValue(key);
			if (packetValue == null) { return false; }
			return packetValue.GetValueOrDefault("Unlock", false).AsBool();
		}
		catch
		{
			return false;
		}
	}

	private void ApplyOne(Node item, string type, bool unlocked, Texture2D tex)
	{
		if (item == null || !GodotObject.IsInstanceValid(item)) { return; }
		Sprite2D marker = item.GetNodeOrNull<Sprite2D>(MarkerName);
		if (marker == null || !GodotObject.IsInstanceValid(marker))
		{
			marker = new Sprite2D();
			marker.Name = MarkerName;
			marker.Texture = tex;
			marker.Scale = Vector2.One * MarkerScale;
			//植物卡与试玩关卡卡片同一个类 ⇒直接照抄 (40,25)；皮肤图标小一圈 ⇒用 (24,16)
			marker.Position = (type == "Feature") ? SkinMarkerPos : PacketMarkerPos;
			item.AddChild(marker, forceReadableName: false, Node.InternalMode.Disabled);
			if (_log) { Info("新增√：" + item.Name + "（" + type + "，" + (unlocked ? "已兑换" : "未兑换") + "）。"); }
		}
		else if (marker.Texture == null)
		{
			marker.Texture = tex;
		}
		marker.Visible = unlocked;
	}

	private void HideAllMarkers()
	{
		try
		{
			DialogManager dm = DialogManager.Instance;
			if (dm == null || !GodotObject.IsInstanceValid(dm)) { return; }
			Node layer = dm.GetNodeOrNull("DialogLayer");
			if (layer == null || !GodotObject.IsInstanceValid(layer)) { return; }
			foreach (Node child in layer.GetChildren())
			{
				if (!(child is OnlineLevelExchange dialog)) { continue; }
				Node dragMenu = FindDragMenu(dialog);
				if (dragMenu == null) { continue; }
				foreach (Node item in dragMenu.GetChildren())
				{
					if (item == null || !GodotObject.IsInstanceValid(item)) { continue; }
					Sprite2D marker = item.GetNodeOrNull<Sprite2D>(MarkerName);
					if (marker != null && GodotObject.IsInstanceValid(marker)) { marker.Visible = false; }
				}
			}
			_lastDialogId =0UL;
			_lastItemCount = -1;
			_lastIndex = -1;
			_lastMode = "";
		}
		catch { }
	}

	private void RemoveAllMarkers()
	{
		DialogManager dm = DialogManager.Instance;
		if (dm == null || !GodotObject.IsInstanceValid(dm)) { return; }
		Node layer = dm.GetNodeOrNull("DialogLayer");
		if (layer == null || !GodotObject.IsInstanceValid(layer)) { return; }
		foreach (Node child in layer.GetChildren())
		{
			if (!(child is OnlineLevelExchange dialog)) { continue; }
			Node dragMenu = FindDragMenu(dialog);
			if (dragMenu == null) { continue; }
			foreach (Node item in dragMenu.GetChildren())
			{
				if (item == null || !GodotObject.IsInstanceValid(item)) { continue; }
				Sprite2D marker = item.GetNodeOrNull<Sprite2D>(MarkerName);
				if (marker != null && GodotObject.IsInstanceValid(marker)) { marker.QueueFree(); }
			}
		}
	}

	// ================================================================工具

	private Texture2D ResolveTexture()
	{
		if (_textureResolved) { return _texture; }
		_textureResolved = true;
		try
		{
			_texture = GD.Load<Texture2D>(FinishTextureUid);
		}
		catch (Exception ex)
		{
			_texture = null;
			if (!_textureWarned) { _textureWarned = true; SafeWarn("加载对勾贴图失败：" + ex.Message); }
		}
		if (_texture == null && !_textureWarned)
		{
			_textureWarned = true;
			SafeWarn("加载对勾贴图失败（uid=" + FinishTextureUid + "），本 Mod不显示任何对勾。");
		}
		return _texture;
	}

	private string SafeStr(string s)
	{
		return s ?? "";
	}

	private void Info(string msg)
	{
		if (!_log) { return; }
		try { GD.Print(LogPrefix + msg); } catch { }
	}

	private void SafeWarn(string msg)
	{
		try { GD.PushWarning(LogPrefix + msg); } catch { }
	}
}
