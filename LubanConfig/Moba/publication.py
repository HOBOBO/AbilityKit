"""Validated, reversible publication of generated MOBA artifacts."""

import json
import hashlib
import os
import shutil
import tempfile
from dataclasses import dataclass
from html import escape
from pathlib import Path


_MISSING = object()
WORKBOOK_IMPACT_TABLES = ("search_query_templates", "motion_groups")


def workbook_impact_inputs(root, production, resources, published):
    """Capture the files used for workbook impact evidence, not the running game."""
    paths = {path for path in production.rglob("*") if path.is_file() and
             path.suffix in (".xlsx", ".xml", ".json", ".conf") and not path.name.startswith("~$")}
    paths.update((resources / "moba/skill_flows.json", resources / "ability/ability_trigger_plans.json"))
    paths.update((resources / "ability/rules").rglob("*.json"))
    paths.update(published / f"{table}.json" for table in WORKBOOK_IMPACT_TABLES)
    return [{"path": path.relative_to(root).as_posix(),
             "sha256": hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else None}
            for path in sorted(paths)]


def workbook_impact(tables, edges, triggers, published, stable_action_id):
    """Project a bounded index of declared uses and explicit published motion arguments."""
    owner_tables = {"skills", "spawn_summon_action_templates", "motion_groups"}
    names = {(table, row["Id"]): row.get("Name", "") for table in owner_tables for row in tables.get(table, ())}
    uses = []
    for edge in edges:
        if edge["target"] not in WORKBOOK_IMPACT_TABLES:
            continue
        owner, _, identity = edge["source"].partition("/")
        if owner not in owner_tables or not identity.isdigit():
            continue
        uses.append({"table": edge["target"], "id": edge["targetId"], "owner": owner, "ownerId": int(identity),
                     "name": names.get((owner, int(identity)), ""), "field": edge["field"]})

    actions = {stable_action_id(name): name for name in ("dash", "jump", "pull")}
    aliases = ("motion_group_id", "motiongroupid", "motion_group", "motiongroup", "group_id", "groupid")
    unresolved = []
    for trigger in triggers:
        for index, action in enumerate(trigger.get("Actions", ()), start=1):
            name = actions.get(action.get("ActionId"))
            if name is None:
                continue
            args = {key.lower(): value for key, value in (action.get("Args") or {}).items()}
            param = next((args[key] for key in aliases if key in args), None)
            usage = {"table": "motion_groups", "owner": "triggers", "ownerId": trigger["TriggerId"],
                     "name": name, "field": f"动作 {index} · 运动组"}
            constant = isinstance(param, dict) and param.get("Kind") == "Const" and param.get("Scale", 1) == 1
            value = param.get("ConstValue", 0) if constant else None
            if type(value) in (int, float) and 0 < value <= 2147483647 and int(value) == value:
                uses.append(dict(usage, id=int(value)))
            else:
                reason = "未指定显式组" if param is None or value == 0 else "参数无法静态确认"
                unresolved.append(dict(usage, reason=reason))

    versions = {}
    for table in WORKBOOK_IMPACT_TABLES:
        path = published / f"{table}.json"
        baseline = _indexed(json.loads(path.read_text(encoding="utf-8-sig"))) if path.is_file() else None
        source = {row["Id"]: row for row in tables[table]}
        versions[table] = {"publishedIds": sorted(baseline) if baseline is not None else None,
                           "changedIds": sorted(identity for identity, row in source.items()
                                                if baseline is not None and row != baseline.get(identity))}
    return {"schema": 1, "uses": uses, "unresolvedMotion": unresolved, "versions": versions}


def _indexed(rows):
    if not isinstance(rows, list):
        return None
    for key in ("Id", "RowId", "BrainId"):
        if all(isinstance(row, dict) and type(row.get(key)) is int for row in rows):
            indexed = {row[key]: row for row in rows}
            if len(indexed) == len(rows):
                return indexed
    return None


def _fields(before, after, prefix=""):
    if isinstance(before, dict) and isinstance(after, dict):
        for key in sorted(before.keys() | after.keys()):
            yield from _fields(before.get(key, _MISSING), after.get(key, _MISSING),
                               f"{prefix}.{key}" if prefix else key)
    elif before != after:
        yield prefix or "文档", before, after


def _json_changes(before, after):
    old_rows, new_rows = _indexed(before), _indexed(after)
    if old_rows is None or new_rows is None:
        return [(None, field, old, new) for field, old, new in _fields(before, after)]
    return [(identity, field, old, new) for identity in sorted(old_rows.keys() | new_rows.keys())
            for field, old, new in _fields(old_rows.get(identity, _MISSING), new_rows.get(identity, _MISSING))]


def _display(value):
    if value is _MISSING:
        return "—"
    text = json.dumps(value, ensure_ascii=False, sort_keys=True)
    return escape(text if len(text) <= 600 else text[:600] + "…（已截断）")


def _affected_rows(seeds, edges, tables, root):
    reverse = {}
    for edge in edges:
        source = edge["source"].split("/")
        if len(source) >= 2 and source[1].isdigit():
            reverse.setdefault((edge["target"], edge["targetId"]), set()).add((source[0], int(source[1])))
    affected = set(seeds)
    pending = list(seeds)
    while pending:
        for dependent in reverse.get(pending.pop(), set()) - affected:
            affected.add(dependent)
            pending.append(dependent)
    manifest = json.loads((root / "tools/moba-hero-manifest.json").read_text(encoding="utf-8-sig"))
    coverage = json.loads((root / "tools/moba-hero-acceptance-coverage.json").read_text(encoding="utf-8-sig"))
    gates = {row["heroId"]: row for row in coverage["heroes"]}
    registered = {row["characterId"]: gates.get(row["acceptanceHeroId"]) for row in manifest["heroes"]}
    rows = []
    for table, identity in sorted(affected):
        if table not in ("characters", "skills"):
            continue
        entry = next((row for row in tables.get(table, ()) if row.get("Id") == identity), {})
        fixture = registered.get(identity) if table == "characters" else None
        rows.append(("英雄" if table == "characters" else "技能", identity, entry.get("Name", ""),
                     fixture["gate"] if fixture else "未定位专属门禁"))
    return rows


def write_publication_preview(path, blockers=(), artifacts=(), affected=()):
    blockers_html = "".join(f"<li><pre>{escape(error)}</pre></li>" for error in blockers)
    status = "存在阻断，不能发布" if blockers else "预检通过（未发布）"
    rows = "".join(f"<tr><td>{kind}</td><td>{identity}</td><td>{escape(str(name))}</td><td>{escape(gate)}</td></tr>"
                   for kind, identity, name, gate in affected)
    groups = "".join(artifacts)
    html = f"""<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1"><title>MOBA 内容发布预检</title>
<style>
body{{font:15px system-ui,sans-serif;margin:2rem auto;padding:0 1rem;max-width:1100px;color:#182439;background:#f2f5fa}}
section{{margin:1rem 0;padding:1rem 1.25rem;border:1px solid #ccd6e4;border-radius:8px;background:white}}
summary{{cursor:pointer;padding:.55rem 0;overflow-wrap:anywhere}} table{{width:100%;border-collapse:collapse}}
th,td{{text-align:left;padding:.45rem;vertical-align:top;border-bottom:1px solid #dce3ec;overflow-wrap:anywhere}}
pre{{white-space:pre-wrap;overflow-wrap:anywhere}} strong{{color:{'#aa2525' if blockers else '#166449'}}}
</style><h1>MOBA 内容发布预检</h1><p><strong>{status}</strong> · 仅比较当前源与磁盘上的发布基线，不写正式产物。</p>
<section><h2>阻断项</h2>{'<ul>' + blockers_html + '</ul>' if blockers else '<p>未发现阻断。</p>'}</section>
<section><h2>影响范围与建议验收</h2><p>先跑 <code>moba-content-contracts</code>。下方基于当前配置引用推导，不代表已运行或覆盖所有间接影响。</p>
{'<table><tr><th>类型</th><th>ID</th><th>名称</th><th>建议门禁</th></tr>' + rows + '</table>' if rows else '<p>未定位到具体英雄或技能；仍应检查下方产物。</p>'}</section>
<section><h2>待变更产物 · {len(artifacts)} 项</h2>{groups or '<p>没有可列出的产物差异。</p>'}</section></html>"""
    path.write_text(html, encoding="utf-8")


@dataclass(frozen=True)
class Artifact:
    destination: Path
    content: bytes | None
    owner: str


class PublicationPlan:
    def __init__(self, allowed_roots):
        self.roots = tuple(root.resolve() for root in allowed_roots)
        self.artifacts = {}

    def add(self, destination, content, owner):
        destination = Path(destination).resolve()
        if not any(destination.is_relative_to(root) for root in self.roots):
            raise ValueError(f"publication target outside owned roots: {destination}")
        key = str(destination).casefold()
        if key in self.artifacts:
            previous = self.artifacts[key]
            raise ValueError(f"duplicate publication target: {destination} ({previous.owner}, {owner})")
        if content is not None and not isinstance(content, bytes):
            raise TypeError(f"publication content must be bytes: {destination}")
        self.artifacts[key] = Artifact(destination, content, owner)

    def add_tree(self, source, destination, suffix, owner):
        for file in sorted(Path(source).rglob(f"*.{suffix}")):
            self.add(Path(destination) / file.relative_to(source), file.read_bytes(), owner)

    def remove(self, destination, owner):
        self.add(destination, None, owner)

    @staticmethod
    def _equal(path, content):
        if content is None:
            return not path.exists()
        if not path.is_file():
            return False
        existing = path.read_bytes()
        if path.suffix == ".json":
            try:
                return json.loads(existing.decode("utf-8-sig")) == json.loads(content.decode("utf-8-sig"))
            except (UnicodeDecodeError, json.JSONDecodeError):
                return False
        if path.suffix == ".cs":
            return existing.replace(b"\r\n", b"\n") == content.replace(b"\r\n", b"\n")
        return existing == content

    def differences(self):
        return [artifact for artifact in self.artifacts.values()
                if not self._equal(artifact.destination, artifact.content)]

    def check(self):
        differences = self.differences()
        if differences:
            paths = ", ".join(str(item.destination) for item in differences[:5])
            raise ValueError(f"published artifacts differ ({len(differences)}): {paths}")

    def report(self, root, sources):
        root = Path(root).resolve()
        source_rows = [{"path": str(path.resolve().relative_to(root)).replace("\\", "/"),
                        "sha256": hashlib.sha256(path.read_bytes()).hexdigest()}
                       for path in sorted(set(sources))]
        outputs = [{"path": str(item.destination.relative_to(root)).replace("\\", "/"),
                    "owner": item.owner,
                    "sha256": hashlib.sha256(item.content).hexdigest() if item.content is not None else None}
                   for item in sorted(self.artifacts.values(), key=lambda entry: str(entry.destination))]
        return {"sources": source_rows, "outputs": outputs,
                "changes": [str(item.destination.relative_to(root)).replace("\\", "/")
                            for item in self.differences()]}

    def preview(self, path, root, tables, edges, blockers):
        root = Path(root).resolve()
        artifacts, seeds = [], set()
        for artifact in sorted(self.differences(), key=lambda entry: str(entry.destination)):
            target, content = artifact.destination, artifact.content
            relative = target.relative_to(root).as_posix()
            baseline = target.read_bytes() if target.is_file() else None
            action = "移除" if content is None else "新增" if baseline is None else "更新"
            header = f"{action} · {escape(relative)} <small>（{escape(artifact.owner)}）</small>"
            details = ""
            if target.suffix == ".json":
                try:
                    previous = json.loads(baseline) if baseline is not None else []
                    next_value = json.loads(content) if content is not None else []
                    changes = _json_changes(previous, next_value)
                    seeds.update((target.stem, identity) for identity, _, _, _ in changes
                                 if identity is not None and target.stem in tables)
                    items = "".join(f"<tr><td>{identity if identity is not None else '—'}</td><td>{escape(field)}</td>"
                                    f"<td>{_display(old)}</td><td>{_display(new)}</td></tr>"
                                    for identity, field, old, new in changes[:150])
                    if items:
                        details = ("<table><tr><th>记录 ID</th><th>字段</th><th>当前发布值</th><th>候选值</th></tr>"
                                   + items + "</table>" + (f"<p>仅显示前 150 / {len(changes)} 条。</p>" if len(changes) > 150 else ""))
                except (UnicodeDecodeError, json.JSONDecodeError):
                    details = "<p>无法解析 JSON 基线，请检查产物。</p>"
            old_hash = hashlib.sha256(baseline).hexdigest() if baseline is not None else "无"
            new_hash = hashlib.sha256(content).hexdigest() if content is not None else "无"
            artifacts.append(f"<details><summary>{header}</summary>{details}"
                             f"<pre>基线 SHA-256：{old_hash}\n候选 SHA-256：{new_hash}</pre></details>")
        write_publication_preview(path, blockers, artifacts, _affected_rows(seeds, edges, tables, root))

    @staticmethod
    def _pending_file(target, content):
        descriptor, name = tempfile.mkstemp(prefix=".moba-publish-", dir=target.parent)
        path = Path(name)
        try:
            with os.fdopen(descriptor, "wb") as stream:
                stream.write(content)
        except BaseException:
            path.unlink(missing_ok=True)
            raise
        return path

    def apply(self):
        differences = self.differences()
        if not differences:
            return 0
        with tempfile.TemporaryDirectory(prefix="moba-publish-") as temporary:
            backups = {}
            prepared = {}
            applied = []
            try:
                for index, artifact in enumerate(differences):
                    target = artifact.destination
                    if target.exists() and not target.is_file():
                        raise ValueError(f"publication target is not a file: {target}")
                    if target.exists():
                        backup = Path(temporary) / f"backup-{index}"
                        shutil.copy2(target, backup)
                        backups[target] = backup
                    if artifact.content is not None:
                        target.parent.mkdir(parents=True, exist_ok=True)
                        prepared[target] = self._pending_file(target, artifact.content)
                for artifact in differences:
                    target = artifact.destination
                    if artifact.content is None:
                        target.unlink(missing_ok=True)
                    else:
                        os.replace(prepared[target], target)
                    applied.append(target)
            except Exception as error:
                restoration_errors = []
                for target in reversed(applied):
                    try:
                        if target in backups:
                            restored = self._pending_file(target, backups[target].read_bytes())
                            try:
                                os.replace(restored, target)
                            finally:
                                restored.unlink(missing_ok=True)
                        else:
                            target.unlink(missing_ok=True)
                    except OSError as restore_error:
                        restoration_errors.append(f"{target}: {restore_error}")
                if restoration_errors:
                    raise OSError(f"publication failed: {error}; restoration failed: {restoration_errors}") from error
                raise OSError(f"publication failed and was restored: {error}") from error
            finally:
                for path in prepared.values():
                    path.unlink(missing_ok=True)
        return len(differences)
