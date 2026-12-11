using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using System.Linq;

namespace NBC.ActionEditor
{
    public delegate void CallbackFunction();

    public delegate void OpenAssetFunction(Asset asset);

    public static class App
    {
        private static TextAsset _textAsset;
        private static string _savedSourceSnapshot;

        public static CallbackFunction OnInitialize;
        public static CallbackFunction OnDisable;
        public static OpenAssetFunction OnOpenAsset;

        /// <summary>
        /// 源文件及运行导出均写入成功后通知订阅者，参数为 Unity 资产路径。
        /// </summary>
        public static event Action<string> SourceExported;
        
        public static Asset AssetData { get; private set; } = null;

        public static TextAsset TextAsset
        {
            get => _textAsset;
            set
            {
                Stop();
                _textAsset = value;
                _savedSourceSnapshot = null;
                AssetData = null;

                if (_textAsset != null)
                {
                    var obj = Json.Deserialize(typeof(Asset), _textAsset.text);
                    if (obj is Asset asset)
                    {
                        AssetData = asset;
                        asset.Init();
                        OnOpenAsset?.Invoke(AssetData);
                        _savedSourceSnapshot = Json.Serialize(asset);
                        App.Refresh();
                    }
                }
            }
        }

        public static EditorWindow Window;

        public static long Frame;

        public static float Width;

        public static void OnObjectPickerConfig(Object obj)
        {
            if (obj is TextAsset textAsset)
            {
                TextAsset = textAsset;
            }
        }

        public static void SaveAsset()
        {
            if (AssetData == null) return;
            AssetData.OnBeforeSerialize();
            var path = AssetDatabase.GetAssetPath(TextAsset);
            var json = Json.Serialize(AssetData);
            System.IO.File.WriteAllText(path, json);
            _savedSourceSnapshot = json;

            LogicJsonExporter.ExportLogicJson(AssetData, path);
            SourceExported?.Invoke(path);
        }

        /// <summary>
        /// 比较当前编辑内容与本次打开或最近成功写入的源文档。
        /// 不写盘，也不表示派生导出有效；没有打开文档时返回未知。
        /// </summary>
        public static bool? CurrentSourceHasChanges() => AssetData == null || _savedSourceSnapshot == null
            ? null : !string.Equals(_savedSourceSnapshot, Json.Serialize(AssetData), StringComparison.Ordinal);

        public static void OnGUIEnd()
        {
            if (Frame > NeedForceRefreshFrame)
            {
                NeedForceRefresh = false;
            }

            Frame++;
            if (Frame >= long.MaxValue)
            {
                Frame = 0;
            }
        }


        public static void OnUpdate()
        {
            TryAutoSave();
            PlayerUpdate();
        }

        #region AutoSave

        public static DateTime LastSaveTime => _lastSaveTime;

        private static DateTime _lastSaveTime = DateTime.Now;

        /// <summary>
        /// 尝试自动保存
        /// </summary>
        public static void TryAutoSave()
        {
            var timespan = DateTime.Now - _lastSaveTime;
            if (AssetData != null && timespan.TotalSeconds > Prefs.autoSaveSeconds)
            {
                if (CurrentSourceHasChanges() == true) AutoSave();
                else _lastSaveTime = DateTime.Now;
            }
        }

        public static void AutoSave()
        {
            _lastSaveTime = DateTime.Now;
            SaveAsset();
        }

        #endregion

        #region Copy&Cut

        public static IDirectable CopyAsset { get; set; }
        public static bool IsCut { get; set; }

        #endregion

        #region Select

        public static IDirectable[] SelectItems => _selectList.ToArray();
        public static int SelectCount => _selectList.Count;
        private static readonly List<IDirectable> _selectList = new List<IDirectable>();

        public static IDirectable FistSelect => _selectList.Count > 0 ? _selectList.First() : null;

        public static bool CanMultipleSelect { get; set; }

        [System.NonSerialized] private static InspectorPreviewAsset _currentInspectorPreviewAsset;

        public static InspectorPreviewAsset CurrentInspectorPreviewAsset
        {
            get
            {
                if (_currentInspectorPreviewAsset == null)
                {
                    _currentInspectorPreviewAsset = ScriptableObject.CreateInstance<InspectorPreviewAsset>();
                }

                return _currentInspectorPreviewAsset;
            }
        }

        public static void Select(params IDirectable[] objs)
        {
            var change = false;
            if (objs == null)
            {
                if (_selectList.Count > 0) change = true;
            }
            else
            {
                if (objs.Length != _selectList.Count) change = true;
                else
                {
                    var pickCount = 0;
                    foreach (var obj in objs)
                    {
                        if (_selectList.Contains(obj)) pickCount++;
                    }

                    if (pickCount != objs.Length)
                    {
                        change = true;
                    }
                }
            }

            if (!change) return;
            _selectList.Clear();
            if (objs != null)
            {
                foreach (var obj in objs)
                {
                    _selectList.Add(obj);
                }

                Selection.activeObject = CurrentInspectorPreviewAsset;
                EditorUtility.SetDirty(CurrentInspectorPreviewAsset);

                // DirectorUtility.selectedObject = FistSelect;
            }

            if (_selectList.Count == 1 && _selectList[0] is not Clip)
            {
                CanMultipleSelect = true;
            }
            else
            {
                CanMultipleSelect = false;
            }
        }

        public static bool IsSelect(IDirectable directable)
        {
            return _selectList.Contains(directable);
        }

        #endregion

        #region Refresh

        public static bool NeedForceRefresh { get; private set; }
        public static long NeedForceRefreshFrame { get; private set; }

        public static void Refresh()
        {
            NeedForceRefresh = true;
            NeedForceRefreshFrame = Frame;
        }


        public static void Repaint()
        {
            if (Window != null)
            {
                Window.Repaint();
            }
        }

        #endregion

        #region 播放相关

        public static CallbackFunction OnPlay;
        public static CallbackFunction OnStop;

        private static AssetPlayer _player => AssetPlayer.Inst;

        public static bool IsPlay { get; private set; }
        public static bool IsPause { get; private set; }

        public static bool IsRange { get; set; }

        private static double _editorPreviousTime;

        public static void Play(Action callback = null)
        {
            if (Application.isPlaying || AssetData == null)
            {
                return;
            }

            OnPlay?.Invoke();
            IsPlay = true;
            IsPause = false;
            _editorPreviousTime = EditorApplication.timeSinceStartup;
        }

        public static void Pause(bool pause = true)
        {
            IsPause = pause;
            _editorPreviousTime = EditorApplication.timeSinceStartup;
        }

        /// <summary>
        /// 暂停时间轴并立刻预览指定时间，不等待下一次编辑器更新。
        /// </summary>
        public static void Seek(float time)
        {
            if (AssetData == null || Application.isPlaying) return;
            IsPlay = true;
            Pause();
            _player.Sample(time);
            Repaint();
        }

        public static void Stop()
        {
            _player.ResetPreview();
            if (AssetData != null)
                _player.CurrentTime = 0;

            OnStop?.Invoke();
            IsPlay = false;
            IsPause = false;
        }

        public static void StepForward()
        {
            if (Math.Abs(_player.CurrentTime - _player.Length) < 0.00001f)
            {
                Seek(0);
                return;
            }

            Seek(_player.CurrentTime + StepInterval);
        }

        public static void StepBackward()
        {
            if (_player.CurrentTime == 0)
            {
                Seek(_player.Length);
                return;
            }

            Seek(_player.CurrentTime - StepInterval);
        }

        private static float StepInterval => Prefs.timeStepMode == Prefs.TimeStepMode.Frames
            ? 1f / Prefs.FrameRate : Prefs.SnapInterval;


        private static void PlayerUpdate()
        {
            var now = EditorApplication.timeSinceStartup;
            var delta = (float)(now - _editorPreviousTime);
            _editorPreviousTime = now;
            if (!IsPlay || AssetData == null) return;
            if (IsPause || _player.Length <= 0)
            {
                _player.Sample();
                return;
            }

            var nextTime = _player.CurrentTime + delta;
            if (nextTime >= _player.Length)
            {
                _player.Sample(0);
                nextTime = Mathf.Repeat(nextTime, _player.Length);
            }
            _player.Sample(nextTime);
            Repaint();
        }

        #endregion
    }
}
