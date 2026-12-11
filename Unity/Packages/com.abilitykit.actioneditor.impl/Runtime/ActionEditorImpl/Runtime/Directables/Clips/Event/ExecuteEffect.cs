using System.Collections.Generic;
using NBC.ActionEditor;

namespace AbilityKit.ActionEditorImpl
{
    /// <summary>
    /// 在技能阶段内请求角色绑定的施法状态；只导出逻辑打点，不直接播放动画。
    /// </summary>
    [Name("请求施法动作")]
    [Description("按当前技能的 HFSM 绑定请求转换；不能当帧进入则停止本阶段")]
    [Color(0.24f, 0.56f, 0.90f)]
    [Attachable(typeof(SignalTrack))]
    public sealed class RequestCastAction : ClipSignal, IActionTimelineRuntimeClip
    {
        public ActionTimelineRuntimeKind RuntimeKind => ActionTimelineRuntimeKind.Logic;
        public override bool IsValid => true;
        public override string Info => "HFSM · 请求施法动作";

        /// <summary>
        /// 目标由角色技能绑定解析，片段不携带 Trigger 效果或表现资源参数。
        /// </summary>
        public void FillLogicArgs(Dictionary<string, string> args) { }
    }

    [Name("执行技能效果")]
    [Description("在逻辑层执行已配置的效果 ID")]
    [Color(0.86f, 0.28f, 0.19f)]
    [Attachable(typeof(SignalTrack))]
    public class ExecuteEffect : ClipSignal, IActionTimelineRuntimeClip
    {
        [MenuName("效果 ID")] public int effectId;

        [MenuName("Event Tag")] public string eventTag = "";

        [MenuName("效果失败时终止阶段")] public bool abortOnFailure;

        public ActionTimelineRuntimeKind RuntimeKind => ActionTimelineRuntimeKind.Logic;
        public override bool IsValid => effectId > 0;
        public override string Info => "效果 " + effectId;

        public void FillLogicArgs(Dictionary<string, string> args)
        {
            if (args == null) return;
            args["effectId"] = effectId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            args["eventTag"] = eventTag ?? string.Empty;
            args["abortOnFailure"] = abortOnFailure ? "true" : "false";
        }
    }
}
