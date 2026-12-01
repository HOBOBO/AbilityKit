using AbilityKit.Demo.Moba.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor.Diagnostics
{
    internal static class BattleDebugOfflineRelations
    {
        internal static string Caption(BattleDiagnosticOfflineSession session, BattleDiagnosticSessionScope scope,
            in BattleDiagnosticRuntimeObjectReference reference, int frame, bool includeNamedId = true)
        {
            if (!reference.HasRuntimeId) return "未记录";
            var relation = session.ResolveRelation(scope, in reference, frame);
            if (relation.IsAmbiguous) return $"#{reference.RuntimeId}（代次不明）";
            if (relation.ActorSnapshot is BattleDiagnosticActorSummary actor)
                return Identity(BattleDebugDisplayText.ActorKind(actor.Kind), actor.DisplayName, actor.ConfigId, actor.ActorId, includeNamedId);
            if (relation.CatalogEntry is BattleDiagnosticRuntimeObject entry)
                return ObjectCaption(in entry, includeNamedId);
            return $"#{reference.RuntimeId}（仅引用）";
        }

        internal static string Route(BattleDiagnosticOfflineSession session, BattleDiagnosticSessionScope scope,
            in BattleDiagnosticRuntimeObjectReference source, in BattleDiagnosticRuntimeObjectReference target, int frame) =>
            target.HasRuntimeId
                ? $"{Caption(session, scope, in source, frame)} → {Caption(session, scope, in target, frame)}"
                : Caption(session, scope, in source, frame);

        internal static string ObjectCaption(in BattleDiagnosticRuntimeObject item) => ObjectCaption(in item, true);

        private static string ObjectCaption(in BattleDiagnosticRuntimeObject item, bool includeNamedId) => Identity(
            item.ActorKind != BattleDiagnosticActorKind.Unknown ? BattleDebugDisplayText.ActorKind(item.ActorKind) :
                BattleDebugDisplayText.RuntimeObjectKind(item.Kind), item.DisplayName, item.DefinitionId, item.RuntimeId, includeNamedId);

        private static string Identity(string kind, string name, int configId, long id, bool includeNamedId)
        {
            if (string.IsNullOrWhiteSpace(name)) return configId > 0 ? $"{kind} 配置{configId} #{id}" : $"{kind} #{id}";
            return includeNamedId ? $"{name}（{kind}） #{id}" : $"{name}（{kind}）";
        }

        internal static string ObjectRoute(BattleDiagnosticOfflineSession session, in BattleDiagnosticRuntimeObject item)
        {
            var frame = ObjectFrame(in item);
            var scope = session.SessionInfo.Scope;
            var source = BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, item.SourceActorId, 0);
            var target = BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, item.TargetActorId, 0);
            var owner = BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, item.OwnerActorId, 0);
            var route = $"来源：{Route(session, scope, in source, in target, frame)}";
            if (owner.HasRuntimeId && item.OwnerActorId != item.SourceActorId)
                route += $" · 所有者：{Caption(session, scope, in owner, frame)}";
            if (item.RelatedActorId != 0 && item.Kind != BattleDiagnosticRuntimeObjectKind.Actor &&
                item.RelatedActorId != item.SourceActorId && item.RelatedActorId != item.TargetActorId &&
                item.RelatedActorId != item.OwnerActorId)
            {
                var related = BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, item.RelatedActorId);
                route += $" · 关联实体：{Caption(session, scope, in related, frame)}";
            }
            return route;
        }

        public static bool Draw(in BattleDebugContext ctx, BattleDiagnosticSessionScope scope,
            string role, BattleDiagnosticRuntimeObjectReference reference, int frame)
        {
            if (!(ctx.DiagnosticSession is BattleDiagnosticOfflineSession session)) return false;
            if (!reference.HasRuntimeId)
            {
                EditorGUILayout.LabelField($"{role}：未记录", EditorStyles.wordWrappedMiniLabel);
                return true;
            }

            var relation = session.ResolveRelation(scope, in reference, frame);
            using (new EditorGUILayout.HorizontalScope())
            {
                var caption = Caption(session, scope, in reference, frame);
                EditorGUILayout.LabelField(new GUIContent($"{role}：{caption}", Format(in reference, in relation)),
                    EditorStyles.wordWrappedMiniLabel, GUILayout.ExpandWidth(true));
                if (relation.CatalogEntry.HasValue && ctx.OpenObject != null)
                {
                    var selection = BattleDebugNavigation.CreateObjectSelection(scope, relation.CatalogEntry.Value.Reference, frame);
                    if (ctx.WorkspaceState?.Selection != selection &&
                        GUILayout.Button(new GUIContent("查看 →", "按档案、类型、ID 和代次定位"),
                            EditorStyles.miniButton, GUILayout.Width(60)))
                        ctx.OpenObject.Invoke(selection);
                }
                else if (relation.ActorSnapshot.HasValue)
                {
                    DrawSnapshotButton(in ctx, reference.RuntimeId, frame);
                }
            }
            return true;
        }

        public static bool DrawEvent(in BattleDebugContext ctx, in BattleDiagnosticEvent item)
        {
            if (!Draw(in ctx, item.Scope, "来源", item.SourceActor, item.Frame)) return false;
            Draw(in ctx, item.Scope, "目标", item.TargetActor, item.Frame);
            if (item.SubjectObject.HasRuntimeId &&
                ctx.DiagnosticSession is BattleDiagnosticOfflineSession session)
            {
                Draw(in ctx, item.Scope, "事件对象", item.SubjectObject, item.Frame);
                var reference = item.SubjectObject;
                var entry = session.ResolveRelation(item.Scope, in reference, item.Frame).CatalogEntry;
                if (entry.HasValue) DrawObjectActors(in ctx, entry.Value, ObjectFrame(entry.Value));
            }
            return true;
        }

        public static bool DrawObjectActors(in BattleDebugContext ctx, in BattleDiagnosticRuntimeObject item, int frame)
        {
            if (!(ctx.DiagnosticSession is BattleDiagnosticOfflineSession session)) return false;
            var scope = session.SessionInfo.Scope;
            var creation = default(BattleDiagnosticEvent);
            var hasCreation = ctx.ObjectIndex != null && ctx.ObjectIndex.TryGetCreation(in item, out creation);
            if (hasCreation && creation.SourceActor.HasRuntimeId)
                Draw(in ctx, scope, "创建来源", creation.SourceActor, creation.Frame);
            else if (item.Kind != BattleDiagnosticRuntimeObjectKind.Actor || item.SourceActorId != 0)
                DrawActor(in ctx, scope, "目录来源", item.SourceActorId, frame);
            if (item.OwnerActorId != 0)
                DrawActor(in ctx, scope, "所有者", item.OwnerActorId, frame);
            if (hasCreation && creation.TargetActor.HasRuntimeId &&
                (item.TargetActorId == 0 || item.TargetActorId == creation.TargetActorId))
                Draw(in ctx, scope, "目标", creation.TargetActor, creation.Frame);
            else if (item.TargetActorId != 0)
                DrawActor(in ctx, scope, "目标", item.TargetActorId, frame);
            if (item.RelatedActorId != 0 && item.Kind != BattleDiagnosticRuntimeObjectKind.Actor &&
                item.RelatedActorId != item.TargetActorId)
                DrawActor(in ctx, scope, "关联实体", item.RelatedActorId, frame);
            return true;
        }

        internal static void DrawSnapshotButton(in BattleDebugContext ctx, long actorId, int frame)
        {
            if (ctx.SelectActor == null || !GUILayout.Button("查看同帧状态", EditorStyles.miniButton, GUILayout.Width(94))) return;
            ctx.WorkspaceState?.SetFrame(frame);
            ctx.SelectActor.Invoke(actorId);
        }

        public static int ObjectFrame(in BattleDiagnosticRuntimeObject item) => item.CreatedFrame >= 0
            ? item.CreatedFrame
            : item.BackfilledFrame >= 0 ? item.BackfilledFrame : item.DestroyedFrame;

        public static bool DrawActor(in BattleDebugContext ctx, BattleDiagnosticSessionScope scope,
            string role, long id, int frame)
        {
            return Draw(in ctx, scope, role, BattleDiagnosticRuntimeObjectReference.Create(
                BattleDiagnosticRuntimeObjectKind.Actor, id, 0), frame);
        }

        internal static string Format(in BattleDiagnosticRuntimeObjectReference reference,
            in BattleDiagnosticOfflineRelation relation)
        {
            if (relation.IsAmbiguous) return $"{reference} · 同帧存在多代，未匹配";
            if (relation.ActorSnapshot.HasValue)
            {
                var actor = relation.ActorSnapshot.Value;
                var generation = actor.Generation > 0 ? $":{actor.Generation}" : "（未记录代次）";
                var owner = relation.CatalogEntry?.OwnerActorId ?? 0L;
                var ownerText = owner > 0 ? $" · 所有者 #{owner}" : string.Empty;
                var match = reference.IsResolved ? string.Empty : " · 按帧匹配，引用未记录代次";
                return $"#{actor.ActorId}{generation} · {BattleDebugDisplayText.ActorKind(actor.Kind)} {actor.DisplayName}" +
                       $" · 配置 {actor.ConfigId} · F{actor.Frame} 同帧快照 · 阵营 {actor.TeamId}" +
                       $" · HP {actor.Health:0.##}/{actor.MaximumHealth:0.##}{ownerText}{match}";
            }
            if (relation.CatalogEntry.HasValue)
            {
                var entry = relation.CatalogEntry.Value;
                var kind = entry.ActorKind != BattleDiagnosticActorKind.Unknown
                    ? BattleDebugDisplayText.ActorKind(entry.ActorKind) : BattleDebugDisplayText.RuntimeObjectKind(entry.Kind);
                var owner = entry.OwnerActorId > 0 ? $" · 所有者 #{entry.OwnerActorId}" : string.Empty;
                var match = reference.IsResolved ? string.Empty : " · 按帧匹配，引用未记录代次";
                return $"{entry.Reference} · {kind} {entry.DisplayName} · 配置 {entry.DefinitionId}" +
                       $" · 生命周期记录（无同帧状态）{owner}{match}";
            }
            return $"{reference} · 仅有引用，未找到对应证据";
        }
    }
}
