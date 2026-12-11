#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Demo.Moba.Config.Core;
using UnityEditor.PackageManager;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 本机编辑器进程内的请求及回执，不携带世界或配置服务引用。
    /// </summary>
    internal static class MobaLocalBattleReloadBus
    {
        internal static Guid SessionId { get; private set; }
        internal static event Action<Request> Requested;
        internal static event Action<Receipt> Reported;

        internal static void Open(Guid sessionId) => SessionId = sessionId;
        internal static void Close(Guid sessionId)
        {
            if (SessionId == sessionId) SessionId = Guid.Empty;
        }

        internal static void Send(Request request) => Requested?.Invoke(request);
        internal static void Report(Request request, Status status, string detail) => Reported?.Invoke(new Receipt(request, status, detail));

        internal enum Status { Waiting, Applied, Observed, Unchanged, Rejected }

        internal readonly struct Request
        {
            internal readonly Guid Id;
            internal readonly Guid Session;
            internal readonly string Revision;

            internal Request(Guid id, Guid session, string revision) => (Id, Session, Revision) = (id, session, revision);
        }

        internal readonly struct Receipt
        {
            internal readonly Request Request;
            internal readonly Status Status;
            internal readonly string Detail;

            internal Receipt(Request request, Status status, string detail) => (Request, Status, Detail) = (request, status, detail);
        }

        /// <summary>
        /// 从固定发布位置读取已落盘产物；调用双方分别读取，只比较版本戳。
        /// </summary>
        internal sealed class PublishedFiles
        {
            internal const string FlowResource = "moba/skill_flows.json";
            internal const string VfxResource = "vfx/vfx";
            private const string Package = "Packages/com.abilitykit.demo.moba.view.runtime";
            internal readonly string Flows;
            internal readonly string Triggers;
            internal readonly byte[] Projectiles;
            internal readonly byte[] Buffs;
            internal readonly byte[] Areas;
            internal readonly string Vfx;
            internal readonly string PresentationTemplates;
            internal readonly string Revision;

            private PublishedFiles(string flows, string triggers, byte[] projectiles, byte[] buffs, byte[] areas,
                string vfx, string presentationTemplates)
            {
                Flows = flows;
                Triggers = triggers;
                Projectiles = projectiles;
                Buffs = buffs;
                Areas = areas;
                Vfx = vfx;
                PresentationTemplates = presentationTemplates;
                using var sha = SHA256.Create();
                var bytes = Encoding.UTF8.GetBytes(flows.Length + ":" + flows + triggers.Length + ":" + triggers +
                    Convert.ToBase64String(projectiles) + ":" + Convert.ToBase64String(buffs) + ":" + Convert.ToBase64String(areas) +
                    ":" + vfx.Length + ":" + vfx + presentationTemplates.Length + ":" + presentationTemplates);
                Revision = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }

            internal PublishedFiles With(string flows = null, string triggers = null, byte[] projectiles = null,
                byte[] buffs = null, byte[] areas = null, string vfx = null, string presentationTemplates = null) =>
                new PublishedFiles(flows ?? Flows, triggers ?? Triggers, projectiles ?? Projectiles, buffs ?? Buffs, areas ?? Areas,
                    vfx ?? Vfx, presentationTemplates ?? PresentationTemplates);

            internal static PublishedFiles Read()
            {
                var package = PackageInfo.FindForAssetPath(Package + "/package.json");
                var root = Path.Combine(package?.resolvedPath ?? Package, "Resources");
                return new PublishedFiles(File.ReadAllText(Path.Combine(root, FlowResource)),
                    File.ReadAllText(Path.Combine(root, "ability/ability_trigger_plans.json")),
                    ReadTable(MobaConfigPaths.ProjectilesFile), ReadTable(MobaConfigPaths.BuffsFile), ReadTable(MobaConfigPaths.AoesFile),
                    File.ReadAllText(Path.Combine(root, VfxResource + ".json")),
                    File.ReadAllText(Path.Combine(root, MobaPresentationTemplateResolver.TemplateResourcePath + ".json")));

                byte[] ReadTable(string table) => File.ReadAllBytes(Path.Combine(root, MobaLubanConfigGroups.BinaryDirectory, table + ".bytes"));
            }
        }
    }
}
#endif
