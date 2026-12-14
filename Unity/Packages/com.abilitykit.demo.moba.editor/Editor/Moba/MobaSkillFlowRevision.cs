using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 用相同的运行时结构比较单个技能的前摇、施放绑定及其 Flow 内容，不代表整个战斗配置版本。
    /// </summary>
    internal static class MobaSkillFlowRevision
    {
        internal static string FromLoaded(MobaConfigDatabase configs, int skillId) =>
            skillId > 0 && configs.TryGetSkill(skillId, out var skill)
                ? Compute(skillId, skill.PreCastFlowId, skill.CastFlowId,
                    id => configs.TryGetSkillFlow(id, out var flow) ? flow : null)
                : null;

        internal static string Compute(int skillId, int preCastId, int castId, Func<int, SkillFlowMO> resolve)
        {
            if (skillId <= 0 || (preCastId <= 0 && castId <= 0)) return null;
            var preCast = preCastId > 0 ? resolve(preCastId) : null;
            var cast = castId == preCastId ? preCast : castId > 0 ? resolve(castId) : null;
            if ((preCastId > 0 && preCast == null) || (castId > 0 && cast == null)) return null;
            var content = new JObject
            {
                ["skill"] = skillId,
                ["preCast"] = RevisionContent(preCast),
                ["cast"] = RevisionContent(cast)
            };
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(content.ToString(Formatting.None))))
                .Replace("-", string.Empty).ToLowerInvariant();
        }

        private static JToken RevisionContent(SkillFlowMO flow)
        {
            if (flow == null) return JValue.CreateNull();
            var content = (JObject)MobaSkillPipelineExporter.RuntimeContent(flow);
            var emptyTags = content.Descendants().OfType<JProperty>().Where(property =>
                property.Name == nameof(SkillTimelineEventDTO.EventTag) &&
                property.Value.Type == JTokenType.String && property.Value.Value<string>() == string.Empty).ToArray();
            foreach (var property in emptyTags) property.Remove();
            return content;
        }

        internal static string Short(string revision) => revision?.Substring(0, 12);

        internal static string DescribeProgress(string authored, string published, string sampled, bool unsaved)
        {
            var current = authored == null ? "作者 Flow 缺失或无法编译；请打开「变更与校验」。"
                : published == null ? "无法核对已发布 Flow；请打开「变更与校验」。"
                : authored == published ? "当前技能的作者 Flow 与已发布版本一致。"
                : unsaved ? "当前作者 Flow 与发布版不同，且 SkillFlowCO 有未保存修改；请先保存，再检查发布差异。"
                : "已保存、未发布：当前作者 Flow 与发布版不同；可预检并发布 Flow。";
            var preview = published == null ? "预览版本暂不可核对。"
                : sampled == published ? $"预览已重跑：Flow {Short(published)}。"
                : $"已发布 / 预览未重跑：Flow {Short(published)}；可刷新战斗预览。";
            var fingerprints = $"当前编译 {Short(authored) ?? "未知"} · 已发布 {Short(published) ?? "未知"} · 用例加载 {Short(sampled) ?? "暂无"}";
            return current + "\n" + preview + "\n" + fingerprints;
        }
    }
}
