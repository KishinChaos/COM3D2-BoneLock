// BoneLock v0.1
// 在摄影模式（或任意场景）中锁定女仆的指定骨骼节点：
// 锁定的骨骼保持「采样时」的局部旋转，其余骨骼继续跟随动作，
// 子骨骼照常随父骨骼移动（相对父骨骼的关系保持不变）。
//
// 原理：COM3D2 的女仆动作由 Legacy Animation 每帧把采样结果写入骨骼
// localRotation；摄影模式的「姿势编辑」(PoseEditWindow / IKManager) 改的
// 也是同一批骨骼的 localRotation，所以播放动作时编辑会被覆盖。
// 本插件在 TBody.SkinMeshUpdate()（LateUpdate 末尾、CPU 蒙皮之前）的
// Harmony prefix 里，把被锁定骨骼的 localRotation 写回采样值。
//
// 目标游戏: COM3D2 (Unity 5.6 / CLR 2.0 / BepInEx 5.4.x)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace COM3D2.BoneLock
{
    // 一个可锁定节点。Bone 是 TBody.GetBone() 的骨骼名；
    // 以 "@parent:" 开头表示取该骨骼的父节点。
    internal struct BoneDef
    {
        public readonly string Bone;
        public readonly string Label;
        public readonly int Group;

        public BoneDef(string bone, string label, int group)
        {
            Bone = bone;
            Label = label;
            Group = group;
        }
    }

    internal sealed class BoneSlot
    {
        public readonly string Bone;
        public readonly string Label;
        public readonly int Group;
        public bool Locked;
        public Quaternion Rotation;
        public bool LockPosition;
        public Vector3 Position;

        public BoneSlot(BoneDef def)
        {
            Bone = def.Bone;
            Label = def.Label;
            Group = def.Group;
            Rotation = Quaternion.identity;
            Position = Vector3.zero;
        }
    }

    internal sealed class MaidLock
    {
        public Maid Maid;
        public string Guid;
        public readonly List<BoneSlot> Slots = new List<BoneSlot>();
        public readonly Dictionary<string, Transform> Bones = new Dictionary<string, Transform>();

        public int LockedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Slots.Count; i++) if (Slots[i].Locked) n++;
                return n;
            }
        }
    }

    internal static class BoneCatalog
    {
        // 分组顺序与游戏 PoseEditWindow 的 体/右手/左手/右腿/左腿 一致
        public static readonly string[] GroupNames = { "身体", "右手手指", "左手手指", "右脚趾", "左脚趾" };

        // 与 IKManager.BoneType 一一对应（顺序、骨骼名均按 CreateBoneDic 的映射），共 74 个。
        public static readonly BoneDef[] Defs =
        {
            new BoneDef("@parent:Bip01",     "顶部固定（整体）", 0),
            new BoneDef("Bip01",             "根 Bip01",       0),
            new BoneDef("Bip01 Head",        "头",             0),
            new BoneDef("Bip01 Neck",        "颈",             0),
            new BoneDef("Bip01 Pelvis",      "骨盆",           0),
            new BoneDef("Bip01 Spine",       "脊椎 0",         0),
            new BoneDef("Bip01 Spine0a",     "脊椎 1",         0),
            new BoneDef("Bip01 Spine1",      "脊椎 2",         0),
            new BoneDef("Bip01 Spine1a",     "脊椎 3",         0),
            new BoneDef("Mune_R",            "右胸",           0),
            new BoneDef("Bip01 R Clavicle",  "右锁骨",         0),
            new BoneDef("Bip01 R UpperArm",  "右上臂",         0),
            new BoneDef("Bip01 R Forearm",   "右前臂（肘）",   0),
            new BoneDef("Bip01 R Hand",      "右手",           0),
            new BoneDef("Hip_R",             "右胯",           0),
            new BoneDef("Bip01 R Thigh",     "右大腿",         0),
            new BoneDef("Bip01 R Calf",      "右小腿（膝）",   0),
            new BoneDef("Bip01 R Foot",      "右脚",           0),
            new BoneDef("Mune_L",            "左胸",           0),
            new BoneDef("Bip01 L Clavicle",  "左锁骨",         0),
            new BoneDef("Bip01 L UpperArm",  "左上臂",         0),
            new BoneDef("Bip01 L Forearm",   "左前臂（肘）",   0),
            new BoneDef("Bip01 L Hand",      "左手",           0),
            new BoneDef("Hip_L",             "左胯",           0),
            new BoneDef("Bip01 L Thigh",     "左大腿",         0),
            new BoneDef("Bip01 L Calf",      "左小腿（膝）",   0),
            new BoneDef("Bip01 L Foot",      "左脚",           0),

            // 右手：拇指 / 食指 / 中指 / 无名指 / 小指，各 根-中-末
            new BoneDef("Bip01 R Finger0",   "右拇指·根", 1),
            new BoneDef("Bip01 R Finger01",  "右拇指·中", 1),
            new BoneDef("Bip01 R Finger02",  "右拇指·末", 1),
            new BoneDef("Bip01 R Finger1",   "右食指·根", 1),
            new BoneDef("Bip01 R Finger11",  "右食指·中", 1),
            new BoneDef("Bip01 R Finger12",  "右食指·末", 1),
            new BoneDef("Bip01 R Finger2",   "右中指·根", 1),
            new BoneDef("Bip01 R Finger21",  "右中指·中", 1),
            new BoneDef("Bip01 R Finger22",  "右中指·末", 1),
            new BoneDef("Bip01 R Finger3",   "右无名指·根", 1),
            new BoneDef("Bip01 R Finger31",  "右无名指·中", 1),
            new BoneDef("Bip01 R Finger32",  "右无名指·末", 1),
            new BoneDef("Bip01 R Finger4",   "右小指·根", 1),
            new BoneDef("Bip01 R Finger41",  "右小指·中", 1),
            new BoneDef("Bip01 R Finger42",  "右小指·末", 1),

            // 左手
            new BoneDef("Bip01 L Finger0",   "左拇指·根", 2),
            new BoneDef("Bip01 L Finger01",  "左拇指·中", 2),
            new BoneDef("Bip01 L Finger02",  "左拇指·末", 2),
            new BoneDef("Bip01 L Finger1",   "左食指·根", 2),
            new BoneDef("Bip01 L Finger11",  "左食指·中", 2),
            new BoneDef("Bip01 L Finger12",  "左食指·末", 2),
            new BoneDef("Bip01 L Finger2",   "左中指·根", 2),
            new BoneDef("Bip01 L Finger21",  "左中指·中", 2),
            new BoneDef("Bip01 L Finger22",  "左中指·末", 2),
            new BoneDef("Bip01 L Finger3",   "左无名指·根", 2),
            new BoneDef("Bip01 L Finger31",  "左无名指·中", 2),
            new BoneDef("Bip01 L Finger32",  "左无名指·末", 2),
            new BoneDef("Bip01 L Finger4",   "左小指·根", 2),
            new BoneDef("Bip01 L Finger41",  "左小指·中", 2),
            new BoneDef("Bip01 L Finger42",  "左小指·末", 2),

            // 右脚趾
            new BoneDef("Bip01 R Toe2",      "右脚趾 Toe2·根", 3),
            new BoneDef("Bip01 R Toe21",     "右脚趾 Toe2·中", 3),
            new BoneDef("Bip01 R Toe1",      "右脚趾 Toe1·根", 3),
            new BoneDef("Bip01 R Toe11",     "右脚趾 Toe1·中", 3),
            new BoneDef("Bip01 R Toe0",      "右脚趾 Toe0·根", 3),
            new BoneDef("Bip01 R Toe01",     "右脚趾 Toe0·中", 3),

            // 左脚趾
            new BoneDef("Bip01 L Toe2",      "左脚趾 Toe2·根", 4),
            new BoneDef("Bip01 L Toe21",     "左脚趾 Toe2·中", 4),
            new BoneDef("Bip01 L Toe1",      "左脚趾 Toe1·根", 4),
            new BoneDef("Bip01 L Toe11",     "左脚趾 Toe1·中", 4),
            new BoneDef("Bip01 L Toe0",      "左脚趾 Toe0·根", 4),
            new BoneDef("Bip01 L Toe01",     "左脚趾 Toe0·中", 4),

            // 头部细节 / 胸部
            new BoneDef("Mouth",             "嘴",             0),
            new BoneDef("Mune_L_sub",        "左胸（副）",     0),
            new BoneDef("Mune_R_sub",        "右胸（副）",     0),
            new BoneDef("Nipple_L",          "左乳头",         0),
            new BoneDef("Nipple_R",          "右乳头",         0),
        };
    }

    internal sealed class PresetBone
    {
        public string Bone;
        public Quaternion Rotation;
        public bool Locked;
        public bool LockPosition;
        public Vector3 Position;
    }

    internal sealed class BonePreset
    {
        public string Name;
        public readonly List<PresetBone> Bones = new List<PresetBone>();
    }

    internal static class BoneLockCore
    {
        private sealed class SavedBone
        {
            public string Bone;
            public Quaternion Rotation;
            public bool LockPosition;
            public Vector3 Position;
        }

        private static readonly List<MaidLock> Maids = new List<MaidLock>();
        private static readonly Dictionary<Maid, MaidLock> ByMaid = new Dictionary<Maid, MaidLock>();
        private static readonly Dictionary<TBody, MaidLock> ByBody = new Dictionary<TBody, MaidLock>();
        private static readonly Dictionary<string, List<SavedBone>> Pending = new Dictionary<string, List<SavedBone>>();

        private static bool _loggedApplyError;
        private static bool _dirty;
        private static float _nextSaveTime;

        public static IList<MaidLock> AllMaids { get { return Maids; } }

        public static string ConfigFilePath
        {
            get { return Path.Combine(Path.Combine(Paths.ConfigPath, "BoneLock"), "locks.txt"); }
        }

        public static MaidLock Find(Maid maid)
        {
            if (maid == null) return null;
            MaidLock ml;
            if (ByMaid.TryGetValue(maid, out ml)) return ml;
            return null;
        }

        // 取得（必要时创建）某女仆的锁定数据，并绑定已保存的值
        public static MaidLock Ensure(Maid maid)
        {
            if (maid == null) return null;
            var ml = Find(maid);
            if (ml != null) return ml;

            ml = new MaidLock();
            ml.Maid = maid;
            try
            {
                if (maid.status != null) ml.Guid = maid.status.guid;
            }
            catch { }
            for (int i = 0; i < BoneCatalog.Defs.Length; i++)
                ml.Slots.Add(new BoneSlot(BoneCatalog.Defs[i]));

            Maids.Add(ml);
            ByMaid[maid] = ml;

            if (maid.body0 != null) ByBody[maid.body0] = ml;

            if (!string.IsNullOrEmpty(ml.Guid) && Pending.ContainsKey(ml.Guid))
            {
                ApplySaved(ml, Pending[ml.Guid]);
            }
            return ml;
        }

        private static void ApplySaved(MaidLock ml, List<SavedBone> saved)
        {
            for (int i = 0; i < saved.Count; i++)
            {
                var sb = saved[i];
                for (int j = 0; j < ml.Slots.Count; j++)
                {
                    if (ml.Slots[j].Bone != sb.Bone) continue;
                    ml.Slots[j].Locked = true;
                    ml.Slots[j].Rotation = sb.Rotation;
                    ml.Slots[j].LockPosition = sb.LockPosition;
                    ml.Slots[j].Position = sb.Position;
                    break;
                }
            }
        }

        // 从 CharacterMgr 刷新在场女仆
        public static void Refresh()
        {
            try
            {
                var gm = GameMain.Instance;
                if (gm == null || gm.CharacterMgr == null) return;
                var cm = gm.CharacterMgr;
                int n = cm.GetMaidCount();
                for (int i = 0; i < n; i++)
                {
                    var m = cm.GetMaid(i);
                    if (m != null && !m.boMAN) Ensure(m);
                }
            }
            catch { }
        }

        public static Transform Resolve(MaidLock ml, BoneSlot slot)
        {
            if (ml == null || ml.Maid == null || slot == null) return null;
            var body = ml.Maid.body0;
            if (body == null) return null;

            Transform t;
            if (ml.Bones.TryGetValue(slot.Bone, out t) && t != null) return t;

            if (slot.Bone.StartsWith("@parent:", StringComparison.Ordinal))
            {
                var baseT = body.GetBone(slot.Bone.Substring(8));
                t = baseT != null ? baseT.parent : null;
            }
            else
            {
                t = body.GetBone(slot.Bone);
            }
            ml.Bones[slot.Bone] = t;
            return t;
        }

        public static void Sample(MaidLock ml, BoneSlot slot)
        {
            var t = Resolve(ml, slot);
            if (t == null) return;
            if (slot.Locked) slot.Rotation = t.localRotation;
            if (slot.LockPosition) slot.Position = t.localPosition;
        }

        // 每帧在 TBody.SkinMeshUpdate 之前调用
        public static void Apply(TBody body)
        {
            if (body == null) return;
            try
            {
                MaidLock ml;
                if (!ByBody.TryGetValue(body, out ml))
                {
                    var maid = body.maid;
                    if (maid == null) return;
                    ml = Find(maid);
                    if (ml == null) return;
                    ByBody[body] = ml;
                }

                var slots = ml.Slots;
                for (int i = 0; i < slots.Count; i++)
                {
                    var slot = slots[i];
                    if (!slot.Locked && !slot.LockPosition) continue;
                    var t = Resolve(ml, slot);
                    if (t == null) continue;
                    if (slot.Locked) t.localRotation = slot.Rotation;
                    if (slot.LockPosition) t.localPosition = slot.Position;
                }
            }
            catch (Exception e)
            {
                if (!_loggedApplyError)
                {
                    _loggedApplyError = true;
                    Debug.LogError("[BoneLock] Apply 失败: " + e);
                }
            }
        }

        public static void MarkDirty()
        {
            _dirty = true;
        }

        public static void FlushIfDirty()
        {
            if (!_dirty) return;
            // 拖动圆环时每帧都会 MarkDirty，这里节流，避免每帧写盘
            if (Time.unscaledTime < _nextSaveTime) return;
            _dirty = false;
            _nextSaveTime = Time.unscaledTime + 1f;
            Save();
        }

        // ---------- 存取 ----------
        public static void Save()
        {
            try
            {
                // 先把当前在场女仆的锁定值并入 Pending，
                // 这样切换场景 / 重新加载女仆后 Ensure() 仍能恢复。
                for (int i = 0; i < Maids.Count; i++)
                {
                    var ml = Maids[i];
                    if (ml == null || string.IsNullOrEmpty(ml.Guid)) continue;

                    var list = new List<SavedBone>();
                    for (int j = 0; j < ml.Slots.Count; j++)
                    {
                        var s = ml.Slots[j];
                        if (!s.Locked && !s.LockPosition) continue;
                        var sb = new SavedBone();
                        sb.Bone = s.Bone;
                        sb.Rotation = s.Rotation;
                        sb.LockPosition = s.LockPosition;
                        sb.Position = s.Position;
                        list.Add(sb);
                    }

                    if (list.Count > 0) Pending[ml.Guid] = list;
                    else Pending.Remove(ml.Guid);
                }

                var path = ConfigFilePath;
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var text = new StringBuilder();
                text.AppendLine("# COM3D2 BoneLock v0.3  guid|bone|rx|ry|rz|rw|px|py|pz|lockpos");
                foreach (var kv in Pending)
                {
                    for (int j = 0; j < kv.Value.Count; j++)
                    {
                        var s = kv.Value[j];
                        text.Append(kv.Key).Append('|')
                            .Append(s.Bone).Append('|')
                            .Append(s.Rotation.x.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.Rotation.y.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.Rotation.z.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.Rotation.w.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.Position.x.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.Position.y.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.Position.z.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(s.LockPosition ? "1" : "0")
                            .AppendLine();
                    }
                }
                File.WriteAllText(path, text.ToString(), Encoding.UTF8);
            }
            catch (Exception e)
            {
                Debug.LogError("[BoneLock] 保存失败: " + e);
            }
        }

        public static void Load()
        {
            try
            {
                var path = ConfigFilePath;
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split('|');
                    if (p.Length < 6) continue;

                    float x, y, z, w;
                    if (!float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x)) continue;
                    if (!float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) continue;
                    if (!float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) continue;
                    if (!float.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out w)) continue;

                    Vector3 pos = Vector3.zero;
                    bool lockPos = false;
                    if (p.Length >= 10)
                    {
                        float px, py, pz;
                        if (!float.TryParse(p[6], NumberStyles.Float, CultureInfo.InvariantCulture, out px)) continue;
                        if (!float.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out py)) continue;
                        if (!float.TryParse(p[8], NumberStyles.Float, CultureInfo.InvariantCulture, out pz)) continue;
                        pos = new Vector3(px, py, pz);
                        lockPos = p[9] == "1";
                    }

                    List<SavedBone> list;
                    if (!Pending.TryGetValue(p[0], out list))
                    {
                        list = new List<SavedBone>();
                        Pending[p[0]] = list;
                    }
                    var sb = new SavedBone();
                    sb.Bone = p[1];
                    sb.Rotation = new Quaternion(x, y, z, w);
                    sb.LockPosition = lockPos;
                    sb.Position = pos;
                    list.Add(sb);
                }
                Debug.Log("[BoneLock] 已读取锁定配置: " + path);
            }
            catch (Exception e)
            {
                Debug.LogError("[BoneLock] 读取失败: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(TBody), "SkinMeshUpdate")]
    internal static class TBodySkinMeshUpdatePatch
    {
        [HarmonyPrefix]
        private static void Prefix(TBody __instance)
        {
            BoneLockCore.Apply(__instance);
        }
    }

    [BepInPlugin(Guid, "骨骼锁定", "0.5.1")]
    public class BoneLockPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.jjs.bonelock";

        private ConfigEntry<KeyboardShortcut> _cfgHotkey;
        private ConfigEntry<int> _cfgFontSize;

        private bool _windowVisible;
        private Rect _windowRect = new Rect(40f, 40f, 520f, 700f);
        private Vector2 _scrollMaid;
        private Vector2 _scrollSlots;
        private Maid _selected;
        private int _group;
        private static Font _uiFont;
        private static int _uiFontSize = 13;
        private float _nextRefresh = 0f;

        // ---------- 预设页 ----------
        private int _page;
        private readonly List<BonePreset> _presets = new List<BonePreset>();
        private string _presetName = "";
        private bool _paused;
        private Vector2 _scrollPresets;
        private bool _rebinding;

        // ---------- 3D 骨骼节点手柄 ----------
        private bool _showNodes = true;
        private int _mode; // 0=旋转 1=移动
        private BoneSlot _activeSlot;
        private bool _dragging;
        private int _dragAxis = -1;
        private Camera _dragCam;
        private Vector3 _dragCenter;
        private float _lastAngle;
        private float _dragTotal;
        private Quaternion _dragStartLocal;
        private Vector3 _dragLocalAxis;
        private float _dragDepth;


        private void Awake()
        {
            try
            {
                _cfgHotkey = Config.Bind("General", "Hotkey", new KeyboardShortcut(KeyCode.F6),
                    "呼出/关闭本窗口的快捷键");
                _cfgFontSize = Config.Bind("Display", "FontSize", 13, "界面字号");
                _uiFontSize = Mathf.Clamp(_cfgFontSize.Value, 10, 24);

                BoneLockCore.Load();
                LoadPresets();
                new Harmony(Guid).PatchAll();
                Logger.LogInfo("已挂接 TBody.SkinMeshUpdate");
                Logger.LogInfo("骨骼锁定 v0.5.1 已加载，快捷键: " + _cfgHotkey.Value);
            }
            catch (Exception e)
            {
                Logger.LogError("[BoneLock] 初始化失败: " + e);
            }
        }

        private void Update()
        {
            try
            {
                if (_rebinding)
                {
                    HandleRebind();
                    BoneLockCore.FlushIfDirty();
                    return;
                }
                if (_cfgHotkey.Value.IsDown())
                {
                    _windowVisible = !_windowVisible;
                    if (_windowVisible) RefreshAll();
                }
                if (_windowVisible && Time.unscaledTime >= _nextRefresh)
                {
                    _nextRefresh = Time.unscaledTime + 2f;
                    RefreshAll();
                }
                if (_windowVisible) HandleGizmoInput();
                BoneLockCore.FlushIfDirty();
            }
            catch (Exception e) { Logger.LogError(e); }
        }

        private void RefreshAll()
        {
            BoneLockCore.Refresh();
            var list = BoneLockCore.AllMaids;
            var before = _selected;
            if (_selected == null || list.Count == 0)
            {
                _selected = null;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i].Maid != null) { _selected = list[i].Maid; break; }
                }
            }
            if (_selected != before) _activeSlot = null;
        }

        // ---------- 界面 ----------
        private void OnGUI()
        {
            if (!_windowVisible) return;
            EnsureFont();
            DrawNodeGizmos();

            Font oldFont = GUI.skin.font;
            if (_uiFont != null) GUI.skin.font = _uiFont;

            float w = _windowRect.width;
            float h = _windowRect.height;
            _windowRect = GUI.Window(0x5A3D3, _windowRect, DrawWindow, "骨骼锁定 0.4  (F6)");
            _windowRect.width = w;
            _windowRect.height = h;

            GUI.skin.font = oldFont;
        }

        private void DrawWindow(int id)
        {
            _page = GUILayout.Toolbar(_page, new[] { "骨骼锁定", "预设" });
            DrawHotkeyRow();
            if (_page == 0) DrawBonePage();
            else DrawPresetPage();
            GUI.DragWindow(new Rect(0, 0, 10000, 18));
        }

        private void DrawHotkeyRow()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("呼出键: " + _cfgHotkey.Value);
            if (GUILayout.Button(_rebinding ? "请按新键…（Esc 取消）" : "设置热键", GUILayout.Width(160)))
                _rebinding = !_rebinding;
            GUILayout.EndHorizontal();
        }

        private static bool IsBindableKey(KeyCode kc)
        {
            switch (kc)
            {
                case KeyCode.None:
                case KeyCode.Escape:
                case KeyCode.LeftControl:
                case KeyCode.RightControl:
                case KeyCode.LeftShift:
                case KeyCode.RightShift:
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt:
                case KeyCode.LeftCommand:
                case KeyCode.RightCommand:
                    return false;
            }
            if (kc >= KeyCode.Mouse0 && kc <= KeyCode.Mouse6) return false;
            return true;
        }

        private void HandleRebind()
        {
            if (Input.GetKeyDown(KeyCode.Escape)) { _rebinding = false; return; }

            foreach (KeyCode kc in Enum.GetValues(typeof(KeyCode)))
            {
                if (!IsBindableKey(kc)) continue;
                if (!Input.GetKeyDown(kc)) continue;

                _cfgHotkey.Value = new KeyboardShortcut(kc);
                Config.Save();
                _rebinding = false;
                Logger.LogInfo("[BoneLock] 热键已改为: " + _cfgHotkey.Value);
                return;
            }
        }

        private void DrawBonePage()
        {
            var ml = BoneLockCore.Find(_selected);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("刷新", GUILayout.Width(60))) RefreshAll();
            GUILayout.Label(_selected == null ? "(未选择女仆)" : Describe(_selected));
            GUILayout.EndHorizontal();

            _showNodes = GUILayout.Toggle(_showNodes, "显示 3D 骨骼节点");
            _mode = GUILayout.Toolbar(_mode, new[] { "旋转（圆环）", "移动（IK）", "移动+旋转" });
            GUILayout.Label(_mode == 0
                ? "左键点节点选中 → 拖动彩色圆环旋转（Ctrl 吸附 15°）"
                : _mode == 1
                    ? "左键直接拖动节点：手/脚/手指走 IK，整条肢体跟随，够不到会伸直"
                    : "拖动节点 = 移动（IK）；拖动彩色圆环 = 旋转");

            // 女仆列表
            var list = BoneLockCore.AllMaids;
            _scrollMaid = GUILayout.BeginScrollView(_scrollMaid, GUILayout.Height(46));
            for (int i = 0; i < list.Count; i++)
            {
                var ml2 = list[i];
                if (ml2 == null || ml2.Maid == null) continue;
                bool sel = ml2.Maid == _selected;
                if (GUILayout.Toggle(sel, Describe(ml2.Maid), "Button") != sel)
                {
                    _selected = ml2.Maid;
                    ml = ml2;
                    _activeSlot = null;
                }
            }
            GUILayout.EndScrollView();

            if (ml == null)
            {
                GUILayout.Space(8);
                GUILayout.Label("没有可用女仆。请先进入摄影模式 / 场景。");
                return;
            }

            _group = GUILayout.Toolbar(_group, BoneCatalog.GroupNames);

            float scrollH = Mathf.Max(200f, _windowRect.height - 210f);
            _scrollSlots = GUILayout.BeginScrollView(_scrollSlots, GUILayout.Height(scrollH));
            for (int i = 0; i < ml.Slots.Count; i++)
            {
                var slot = ml.Slots[i];
                if (slot.Group != _group) continue;

                GUILayout.BeginHorizontal();
                string tag = slot.Locked ? (slot.LockPosition ? "[锁+位] " : "[锁] ")
                                         : (slot.LockPosition ? "[位] " : "");
                bool locked = GUILayout.Toggle(slot.Locked, tag + slot.Label + "    " + slot.Bone);
                if (locked != slot.Locked)
                {
                    slot.Locked = locked;
                    if (locked) BoneLockCore.Sample(ml, slot);
                    BoneLockCore.MarkDirty();
                }
                if (GUILayout.Button("◎", GUILayout.Width(24))) _activeSlot = slot;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("全部解锁"))
            {
                for (int i = 0; i < ml.Slots.Count; i++)
                {
                    ml.Slots[i].Locked = false;
                    ml.Slots[i].LockPosition = false;
                }
                BoneLockCore.MarkDirty();
            }
            if (GUILayout.Button("重新采样已锁定"))
            {
                for (int i = 0; i < ml.Slots.Count; i++)
                {
                    if (ml.Slots[i].Locked || ml.Slots[i].LockPosition) BoneLockCore.Sample(ml, ml.Slots[i]);
                }
                BoneLockCore.MarkDirty();
            }
            GUILayout.EndHorizontal();

            GUILayout.Label("本女仆已锁定 " + ml.LockedCount + " 个节点");
            GUILayout.Label("提示：勾选时采样「当前」姿势，请在播放动作前锁定。");
        }

        // ---------- 预设页 ----------
        private static string PresetPath()
        {
            string dir = Path.Combine(Paths.ConfigPath, "BoneLock");
            return Path.Combine(dir, "presets.txt");
        }

        private void DrawPresetPage()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("刷新", GUILayout.Width(60))) RefreshAll();
            GUILayout.Label("女仆: " + (_selected == null ? "(未选择)" : Describe(_selected)));
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            if (GUILayout.Button(_paused ? "继续动作" : "暂停动作")) TogglePause();
            GUILayout.Label(_paused ? "状态: 已暂停（动画时间冻结，可拖骨骼修改）" : "状态: 播放中");

            GUILayout.Space(6);
            GUILayout.Label("预设（保存的是「骨骼锁定」页里已锁定的节点）");
            GUILayout.BeginHorizontal();
            _presetName = GUILayout.TextField(_presetName == null ? "" : _presetName, GUILayout.Width(200));
            if (GUILayout.Button("保存当前锁定")) SaveCurrentPreset();
            GUILayout.EndHorizontal();

            _scrollPresets = GUILayout.BeginScrollView(_scrollPresets,
                GUILayout.Height(Mathf.Max(160f, _windowRect.height - 260f)));
            if (_presets.Count == 0) GUILayout.Label("(还没有预设)");
            for (int i = 0; i < _presets.Count; i++)
            {
                var p = _presets[i];
                if (p == null) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(p.Name + "  (" + p.Bones.Count + " 节点)");
                if (GUILayout.Button("载入", GUILayout.Width(50))) ApplyPreset(p);
                if (GUILayout.Button("删除", GUILayout.Width(50))) { _presets.RemoveAt(i); SavePresets(); break; }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.Label("用法：先锁定/调好姿势 → 输入名字保存 → 下次载入。");
        }

        private void TogglePause()
        {
            _paused = !_paused;
            SetAnimSpeed(_selected, _paused ? 0f : 1f);
        }

        private static void SetAnimSpeed(Maid maid, float speed)
        {
            if (maid == null) return;
            try
            {
                var anim = maid.GetAnimation();
                if (anim == null) return;
                foreach (AnimationState st in anim) st.speed = speed;
            }
            catch (Exception e) { Debug.LogError("[BoneLock] 设置动作速度失败: " + e); }
        }

        private void SaveCurrentPreset()
        {
            var ml = BoneLockCore.Find(_selected);
            if (ml == null) { Logger.LogWarning("[BoneLock] 没有选中女仆"); return; }

            string name = string.IsNullOrEmpty(_presetName) ? "预设" + (_presets.Count + 1) : _presetName.Trim();
            var preset = new BonePreset();
            preset.Name = name;
            for (int i = 0; i < ml.Slots.Count; i++)
            {
                var s = ml.Slots[i];
                if (!s.Locked && !s.LockPosition) continue;
                var pb = new PresetBone();
                pb.Bone = s.Bone;
                pb.Rotation = s.Rotation;
                pb.Locked = s.Locked;
                pb.LockPosition = s.LockPosition;
                pb.Position = s.Position;
                preset.Bones.Add(pb);
            }
            if (preset.Bones.Count == 0) { Logger.LogWarning("[BoneLock] 当前没有锁定任何节点"); return; }

            for (int i = 0; i < _presets.Count; i++)
            {
                if (_presets[i].Name == name) { _presets[i] = preset; SavePresets(); return; }
            }
            _presets.Add(preset);
            SavePresets();
            Logger.LogInfo("[BoneLock] 已保存预设: " + name + " (" + preset.Bones.Count + " 节点)");
        }

        private void ApplyPreset(BonePreset preset)
        {
            var ml = BoneLockCore.Find(_selected);
            if (ml == null || preset == null) return;

            // 预设是完整替换：先清空当前锁定
            for (int i = 0; i < ml.Slots.Count; i++)
            {
                ml.Slots[i].Locked = false;
                ml.Slots[i].LockPosition = false;
            }
            for (int i = 0; i < preset.Bones.Count; i++)
            {
                var pb = preset.Bones[i];
                for (int j = 0; j < ml.Slots.Count; j++)
                {
                    if (ml.Slots[j].Bone != pb.Bone) continue;
                    ml.Slots[j].Locked = pb.Locked;
                    ml.Slots[j].Rotation = pb.Rotation;
                    ml.Slots[j].LockPosition = pb.LockPosition;
                    ml.Slots[j].Position = pb.Position;
                    break;
                }
            }
            BoneLockCore.MarkDirty();
            Logger.LogInfo("[BoneLock] 已载入预设: " + preset.Name);
        }

        private void SavePresets()
        {
            try
            {
                string path = PresetPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var text = new StringBuilder();
                text.AppendLine("# COM3D2 BoneLock presets v1");
                for (int i = 0; i < _presets.Count; i++)
                {
                    var p = _presets[i];
                    text.Append("P|").Append(p.Name).AppendLine();
                    for (int j = 0; j < p.Bones.Count; j++)
                    {
                        var b = p.Bones[j];
                        text.Append("B|").Append(b.Bone).Append('|')
                            .Append(b.Rotation.x.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Rotation.y.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Rotation.z.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Rotation.w.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Position.x.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Position.y.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Position.z.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(b.Locked ? "1" : "0").Append('|')
                            .Append(b.LockPosition ? "1" : "0")
                            .AppendLine();
                    }
                }
                File.WriteAllText(path, text.ToString(), Encoding.UTF8);
            }
            catch (Exception e) { Debug.LogError("[BoneLock] 保存预设失败: " + e); }
        }

        private void LoadPresets()
        {
            try
            {
                string path = PresetPath();
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                BonePreset cur = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split('|');
                    if (p[0] == "P" && p.Length >= 2)
                    {
                        cur = new BonePreset();
                        cur.Name = p[1];
                        _presets.Add(cur);
                    }
                    else if (p[0] == "B" && p.Length >= 11 && cur != null)
                    {
                        float rx, ry, rz, rw, px, py, pz;
                        if (!float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out rx)) continue;
                        if (!float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out ry)) continue;
                        if (!float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out rz)) continue;
                        if (!float.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out rw)) continue;
                        if (!float.TryParse(p[6], NumberStyles.Float, CultureInfo.InvariantCulture, out px)) continue;
                        if (!float.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out py)) continue;
                        if (!float.TryParse(p[8], NumberStyles.Float, CultureInfo.InvariantCulture, out pz)) continue;

                        var pb = new PresetBone();
                        pb.Bone = p[1];
                        pb.Rotation = new Quaternion(rx, ry, rz, rw);
                        pb.Position = new Vector3(px, py, pz);
                        pb.Locked = p[9] == "1";
                        pb.LockPosition = p[10] == "1";
                        cur.Bones.Add(pb);
                    }
                }
                Debug.Log("[BoneLock] 已读取预设: " + _presets.Count + " 个");
            }
            catch (Exception e) { Debug.LogError("[BoneLock] 读取预设失败: " + e); }
        }

        // ---------- 3D 骨骼节点手柄 ----------
        private static Camera GetCamera()
        {
            try
            {
                if (GameMain.Instance != null && GameMain.Instance.MainCamera != null)
                {
                    var c = GameMain.Instance.MainCamera.camera;
                    if (c != null) return c;
                }
            }
            catch { }
            return Camera.main;
        }

        private static Vector2 ToGui(Camera cam, Vector3 world)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            return new Vector2(sp.x, Screen.height - sp.y);
        }

        private static Vector3 AxisVector(int axis)
        {
            if (axis == 0) return Vector3.right;
            if (axis == 1) return Vector3.up;
            return Vector3.forward;
        }

        private static Vector3 RingPoint(int axis, float angle, float radius)
        {
            float x = Mathf.Cos(angle) * radius;
            float y = Mathf.Sin(angle) * radius;
            if (axis == 0) return new Vector3(0f, y, x);   // X 轴环 (YZ 平面)
            if (axis == 1) return new Vector3(x, 0f, y);   // Y 轴环 (XZ 平面)
            return new Vector3(x, y, 0f);                  // Z 轴环 (XY 平面)
        }

        private static float DistancePointSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }

        private static float AxisWorldLength(Camera cam, Vector3 center)
        {
            if (cam == null) return 0.3f;
            float d = Vector3.Distance(cam.transform.position, center);
            return Mathf.Clamp(d * 0.12f, 0.12f, 1.2f);
        }

        private BoneSlot PickNode(Camera cam, Vector2 mouse)
        {
            var ml = BoneLockCore.Find(_selected);
            if (ml == null) return null;
            BoneSlot best = null;
            float bestDist = 14f;
            for (int i = 0; i < ml.Slots.Count; i++)
            {
                var slot = ml.Slots[i];
                if (slot.Group != _group) continue;
                var t = BoneLockCore.Resolve(ml, slot);
                if (t == null) continue;
                Vector3 sp = cam.WorldToScreenPoint(t.position);
                if (sp.z <= 0f) continue;
                float d = Vector2.Distance(mouse, new Vector2(sp.x, Screen.height - sp.y));
                if (d < bestDist) { bestDist = d; best = slot; }
            }
            return best;
        }

        private int PickRing(Camera cam, Vector2 mouse, Vector3 center)
        {
            float radius = AxisWorldLength(cam, center) * 0.95f;
            int best = -1;
            float bestDist = 12f;
            for (int axis = 0; axis < 3; axis++)
            {
                Vector2 prev = Vector2.zero;
                bool hasPrev = false;
                float minD = float.MaxValue;
                for (int i = 0; i <= 36; i++)
                {
                    Vector2 sp = ToGui(cam, center + RingPoint(axis, i * 10f * Mathf.Deg2Rad, radius));
                    if (hasPrev) minD = Mathf.Min(minD, DistancePointSegment(mouse, prev, sp));
                    prev = sp;
                    hasPrev = true;
                }
                if (minD < bestDist) { bestDist = minD; best = axis; }
            }
            return best;
        }

        private void StartDrag(Camera cam, int axis, Transform t, Vector2 mouse)
        {
            _dragging = true;
            _dragAxis = axis;
            _dragCam = cam;
            _dragCenter = t.position;
            _dragStartLocal = t.localRotation;
            Vector3 worldAxis = AxisVector(axis);
            _dragLocalAxis = t.parent != null
                ? t.parent.InverseTransformDirection(worldAxis).normalized
                : worldAxis;
            Vector2 c = ToGui(cam, _dragCenter);
            _lastAngle = Mathf.Atan2(mouse.y - c.y, mouse.x - c.x) * Mathf.Rad2Deg;
            _dragTotal = 0f;
        }

        private void DoDrag(Camera cam, Vector2 mouse)
        {
            var ml = BoneLockCore.Find(_selected);
            if (ml == null || _activeSlot == null) return;
            var t = BoneLockCore.Resolve(ml, _activeSlot);
            if (t == null) return;

            Vector2 c = ToGui(cam, _dragCenter);
            float angle = Mathf.Atan2(mouse.y - c.y, mouse.x - c.x) * Mathf.Rad2Deg;
            float screenDelta = Mathf.DeltaAngle(_lastAngle, angle);
            _lastAngle = angle;
            // 从相机看：轴背向相机时 AngleAxis 正角度=顺时针，朝向相机时=逆时针。
            // 用相机前向和世界轴的点积决定符号，保证鼠标和肢体同向。
            Vector3 worldAxis = AxisVector(_dragAxis);
            float sign = Vector3.Dot(worldAxis, cam.transform.forward) >= 0f ? -1f : 1f;
            _dragTotal += screenDelta * sign;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                _dragTotal = Mathf.Round(_dragTotal / 15f) * 15f;

            t.localRotation = Quaternion.AngleAxis(_dragTotal, _dragLocalAxis) * _dragStartLocal;

            // 拖动的同时锁定：之后每帧由 SkinMeshUpdate 的 prefix 维持这个值
            _activeSlot.Locked = true;
            _activeSlot.Rotation = t.localRotation;
            BoneLockCore.MarkDirty();
        }

        private void HandleGizmoInput()
        {
            var cam = GetCamera();
            if (cam == null) return;

            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            bool overWindow = _windowRect.Contains(mouse);

            if (Input.GetMouseButtonDown(0) && !overWindow)
            {
                var ml = BoneLockCore.Find(_selected);
                var picked = PickNode(cam, mouse);

                // 环优先（模式 0/2），但点在节点中心时以节点为准
                int ringAxis = -1;
                Transform ringT = null;
                if (_mode != 1 && _activeSlot != null)
                {
                    ringT = BoneLockCore.Resolve(ml, _activeSlot);
                    if (ringT != null) ringAxis = PickRing(cam, mouse, ringT.position);
                }

                if (ringAxis >= 0 && (picked == null || _mode == 0))
                {
                    StartDrag(cam, ringAxis, ringT, mouse);
                }
                else if (picked != null)
                {
                    _activeSlot = picked;
                    _dragging = false;
                    _dragAxis = -1;
                    if (_mode != 0)
                    {
                        var t = BoneLockCore.Resolve(ml, picked);
                        if (t != null) StartMove(cam, t);
                    }
                }
            }

            if (_dragging && Input.GetMouseButton(0))
            {
                if (_dragAxis >= 0) DoDrag(cam, mouse);
                else DoMove(cam);
            }

            if (Input.GetMouseButtonUp(0)) { _dragging = false; _dragAxis = -1; }
        }

        private void DrawNodeGizmos()
        {
            if (!_showNodes) return;
            if (Event.current.type != EventType.Repaint) return;

            var ml = BoneLockCore.Find(_selected);
            if (ml == null) return;
            var cam = GetCamera();
            if (cam == null) return;

            Color idle = new Color(0.15f, 0.95f, 1f, 1f);    // 青色：未锁定
            Color locked = new Color(0.2f, 1f, 0.35f, 1f);   // 亮绿：已锁定
            Color active = new Color(1f, 0.85f, 0.1f, 1f);   // 亮黄：当前选中

            for (int i = 0; i < ml.Slots.Count; i++)
            {
                var slot = ml.Slots[i];
                if (slot.Group != _group) continue;
                var t = BoneLockCore.Resolve(ml, slot);
                if (t == null) continue;
                Vector3 sp = cam.WorldToScreenPoint(t.position);
                if (sp.z <= 0f) continue;
                Vector2 gui = new Vector2(sp.x, Screen.height - sp.y);
                DrawDot(gui, slot == _activeSlot ? active : (slot.Locked ? locked : idle),
                    slot == _activeSlot ? 14f : 10f);
            }

            if (_activeSlot != null)
            {
                var t = BoneLockCore.Resolve(ml, _activeSlot);
                if (t != null && _mode != 1) DrawRings(cam, t.position);
            }
        }

        private void StartMove(Camera cam, Transform t)
        {
            _dragging = true;
            _dragAxis = -1;
            _dragCam = cam;
            _dragCenter = t.position;
            _dragDepth = cam.WorldToScreenPoint(t.position).z;
        }

        private void DoMove(Camera cam)
        {
            var ml = BoneLockCore.Find(_selected);
            if (ml == null || _activeSlot == null) return;
            var t = BoneLockCore.Resolve(ml, _activeSlot);
            if (t == null) return;

            // 屏幕坐标 → 世界目标点，深度沿用拖动开始时的骨骼深度
            Vector3 target = cam.ScreenToWorldPoint(
                new Vector3(Input.mousePosition.x, Input.mousePosition.y, _dragDepth));

            Transform P = t.parent;
            Transform G = P != null ? P.parent : null;

            if (G != null && P != null && SolveTwoBoneIK(G, P, t, target, cam))
            {
                // 整条链的旋转都锁定，否则下一帧会被动画打回原形
                LockRotation(ml, G);
                LockRotation(ml, P);
                LockRotation(ml, t);
            }
            else
            {
                // 没有可用的父链（根/骨盆等）：直接平移
                t.position = target;
                LockPosition(ml, t);
            }
            BoneLockCore.MarkDirty();
        }

        // 双骨 IK：让 T 尽量到达 target，臂长不变，够不到就伸直。
        private static bool SolveTwoBoneIK(Transform G, Transform P, Transform T, Vector3 target, Camera cam)
        {
            Vector3 S = G.position;
            Vector3 E = P.position;
            Vector3 H = T.position;

            float L1 = Vector3.Distance(S, E);
            float L2 = Vector3.Distance(E, H);
            if (L1 < 1e-5f || L2 < 1e-5f) return false;

            float maxD = L1 + L2 - 0.0005f;
            float minD = Mathf.Abs(L1 - L2) + 0.0005f;
            float d = Mathf.Clamp(Vector3.Distance(S, target), minD, maxD);
            Vector3 dir = target - S;
            if (dir.sqrMagnitude < 1e-8f) return false;
            dir.Normalize();

            // 余弦定理求肘/膝位置
            float a = (L1 * L1 - L2 * L2 + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, L1 * L1 - a * a));

            // 弯曲方向沿用当前关节的朝向，避免肘部突然翻到另一边
            Vector3 cur = E - S;
            Vector3 bend = cur - Vector3.Project(cur, dir);
            if (bend.sqrMagnitude < 1e-8f)
            {
                bend = Vector3.Cross(dir, cam.transform.forward);
                if (bend.sqrMagnitude < 1e-8f) bend = Vector3.up;
            }
            bend.Normalize();

            Vector3 elbow = S + dir * a + bend * h;

            Quaternion r1 = Quaternion.FromToRotation(E - S, elbow - S);
            G.rotation = r1 * G.rotation;

            E = P.position;
            Vector3 handTarget = S + dir * d;
            Quaternion r2 = Quaternion.FromToRotation(T.position - E, handTarget - E);
            P.rotation = r2 * P.rotation;

            return true;
        }

        private static BoneSlot FindSlot(MaidLock ml, string boneName)
        {
            for (int i = 0; i < ml.Slots.Count; i++)
                if (ml.Slots[i].Bone == boneName) return ml.Slots[i];
            return null;
        }

        private static void LockRotation(MaidLock ml, Transform t)
        {
            var slot = FindSlot(ml, t.name);
            if (slot == null) return;
            slot.Locked = true;
            slot.Rotation = t.localRotation;
        }

        private static void LockPosition(MaidLock ml, Transform t)
        {
            var slot = FindSlot(ml, t.name);
            if (slot == null) return;
            slot.LockPosition = true;
            slot.Position = t.localPosition;
        }

        private void DrawRings(Camera cam, Vector3 center)
        {
            float radius = AxisWorldLength(cam, center) * 0.95f;
            Color[] colors =
            {
                new Color(1f, 0.25f, 0.25f, 0.95f),
                new Color(0.3f, 1f, 0.3f, 0.95f),
                new Color(0.35f, 0.55f, 1f, 0.95f)
            };
            for (int axis = 0; axis < 3; axis++)
            {
                Vector2 prev = Vector2.zero;
                bool hasPrev = false;
                for (int i = 0; i <= 36; i++)
                {
                    Vector2 sp = ToGui(cam, center + RingPoint(axis, i * 10f * Mathf.Deg2Rad, radius));
                    if (hasPrev) DrawLine(prev, sp, colors[axis], _dragging && _dragAxis == axis ? 3f : 1.5f);
                    prev = sp;
                    hasPrev = true;
                }
            }
        }

        private static void DrawDot(Vector2 pos, Color color, float size)
        {
            Color old = GUI.color;
            // 深色描边，避免在浅色皮肤上看不见
            GUI.color = new Color(0.05f, 0.05f, 0.05f, 0.8f);
            GUI.DrawTexture(new Rect(pos.x - size * 0.5f - 2f, pos.y - size * 0.5f - 2f,
                size + 4f, size + 4f), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(pos.x - size * 0.5f, pos.y - size * 0.5f, size, size), Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void DrawLine(Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1f) return;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Color old = GUI.color;
            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), Texture2D.whiteTexture);
            GUIUtility.RotateAroundPivot(-angle, a);
            GUI.color = old;
        }

        private static string Describe(Maid maid)
        {
            if (maid == null) return "(null)";
            string name = null;
            try
            {
                if (maid.status != null)
                {
                    string fn = maid.status.firstName;
                    string ln = maid.status.lastName;
                    name = (ln + " " + fn).Trim();
                }
            }
            catch { }
            if (string.IsNullOrEmpty(name))
                name = maid.gameObject != null ? maid.gameObject.name : "?";

            string tag = maid.boMAN ? "[男]" : "[女仆]";
            string type = string.IsNullOrEmpty(maid.TypeName) ? "" : " (" + maid.TypeName + ")";
            return tag + " " + name + type + " #" + maid.GetInstanceID();
        }

        // ---------- 字体 ----------
        private static void EnsureFont()
        {
            if (_uiFont != null) return;
            try
            {
                string[] names = { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" };
                for (int i = 0; i < names.Length; i++)
                {
                    _uiFont = Font.CreateDynamicFontFromOSFont(names[i], _uiFontSize);
                    if (_uiFont != null) break;
                }
            }
            catch { }
        }
    }
}
