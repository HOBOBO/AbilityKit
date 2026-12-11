using System;
using AbilityKit.Game.Flow;
using UnityEditor;
using static AbilityKit.Game.Flow.MobaLocalBattleReloadBus;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 只读取发布版本、发送值类型请求并显示回执，不访问战斗对象。
    /// </summary>
    internal static class MobaLocalBattleHotReload
    {
        private static Guid _request;
        private static bool _waiting;

        internal static string Message { get; private set; }

        static MobaLocalBattleHotReload()
        {
            Reported += OnReceipt;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode && state != PlayModeStateChange.EnteredEditMode) return;
                _request = Guid.Empty;
                _waiting = false;
                Message = null;
            };
        }

        internal static bool CanSend(out string reason)
        {
            if (_waiting) reason = "已有热重载请求，正在等待帧边界切换。";
            else if (!EditorApplication.isPlaying || SessionId == Guid.Empty)
                reason = "请先进入当前 Unity 的普通本地对局。只支持单一权威世界，不支持启用回滚、独立模拟世界、录制或回放的会话。";
            else { reason = null; return true; }
            return false;
        }

        internal static void Apply()
        {
            if (!CanSend(out var reason)) { Message = reason; return; }
            try
            {
                var version = PublishedFiles.Read().Revision;
                _request = Guid.NewGuid();
                _waiting = true;
                Message = "已请求热重载已发布 Flow、Trigger、投射物、Buff 和 AOE，等待本地宿主处理。";
                Send(new Request(_request, SessionId, version));
            }
            catch (Exception error)
            {
                _waiting = false;
                Message = "未发出热重载请求：" + error.Message;
            }
        }

        private static void OnReceipt(Receipt receipt)
        {
            if (receipt.Request.Id != _request) return;
            _waiting = receipt.Status == Status.Waiting;
            Message = receipt.Status == Status.Rejected ? "未热重载：" + receipt.Detail : receipt.Detail;
        }
    }
}
