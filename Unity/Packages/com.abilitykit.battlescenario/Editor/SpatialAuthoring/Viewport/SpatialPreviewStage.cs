#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 隔离预览只绘制编辑代理，不实例化玩法组件，也不打开或写入任何工程场景。
    /// </summary>
    internal sealed class SpatialPreviewStage : IDisposable
    {
        private PreviewRenderUtility? _preview;
        private Mesh? _box, _sphere;
        private readonly Dictionary<Color, Material> _materials = new Dictionary<Color, Material>();
        internal Camera Camera => Preview.camera;

        private PreviewRenderUtility Preview
        {
            get
            {
                if (_preview != null) return _preview;
                _preview = new PreviewRenderUtility();
                _preview.camera.clearFlags = CameraClearFlags.Color;
                _preview.camera.backgroundColor = new Color(.07f, .11f, .15f);
                _preview.camera.orthographic = true;
                _preview.camera.nearClipPlane = .03f;
                _preview.camera.farClipPlane = 20000f;
                return _preview;
            }
        }

        internal void Box(Vector3 position, Vector3 scale, Color color) => Draw(_box ??= BuildBox(), position, scale, color);
        internal void Sphere(Vector3 position, Vector3 scale, Color color) => Draw(_sphere ??= BuildSphere(), position, scale, color);

        internal void Render(Rect region, Action geometry)
        {
            Preview.BeginPreview(region, GUIStyle.none);
            try
            {
                geometry();
                Preview.Render(allowScriptableRenderPipeline: true);
            }
            finally { Preview.EndAndDrawPreview(region); }
        }

        private void Draw(Mesh mesh, Vector3 position, Vector3 scale, Color color)
        {
            if (!_materials.TryGetValue(color, out var material))
            {
                material = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                material.SetColor("_Color", color);
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                material.SetInt("_ZWrite", 1);
                material.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _materials.Add(color, material);
            }
            Preview.DrawMesh(mesh, Matrix4x4.TRS(position, Quaternion.identity, scale), material, 0);
        }

        private static Mesh BuildBox()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var colors = new List<Color>();
            Face(Vector3.up, Vector3.right, Vector3.forward, 1f);
            Face(Vector3.down, Vector3.right, Vector3.back, .55f);
            Face(Vector3.forward, Vector3.right, Vector3.down, .82f);
            Face(Vector3.back, Vector3.right, Vector3.up, .74f);
            Face(Vector3.right, Vector3.forward, Vector3.up, .66f);
            Face(Vector3.left, Vector3.back, Vector3.up, .9f);
            return MeshFrom(vertices, triangles, colors);

            void Face(Vector3 normal, Vector3 horizontal, Vector3 vertical, float shade)
            {
                var index = vertices.Count;
                vertices.Add((normal - horizontal - vertical) * .5f);
                vertices.Add((normal + horizontal - vertical) * .5f);
                vertices.Add((normal + horizontal + vertical) * .5f);
                vertices.Add((normal - horizontal + vertical) * .5f);
                triangles.AddRange(new[] { index, index + 1, index + 2, index, index + 2, index + 3 });
                for (var corner = 0; corner < 4; corner++) colors.Add(new Color(shade, shade, shade));
            }
        }

        private static Mesh BuildSphere()
        {
            const int rings = 10, strips = 16;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var colors = new List<Color>();
            for (var ring = 0; ring <= rings; ring++)
            for (var strip = 0; strip <= strips; strip++)
            {
                var phi = ring * Mathf.PI / rings;
                var theta = strip * 2 * Mathf.PI / strips;
                var direction = new Vector3(Mathf.Sin(phi) * Mathf.Cos(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(theta));
                vertices.Add(direction * .5f);
                var shade = Mathf.Lerp(.54f, 1f, Mathf.Clamp01(.55f + Vector3.Dot(direction, new Vector3(-.35f, .8f, -.4f)) * .5f));
                colors.Add(new Color(shade, shade, shade));
                if (ring == 0 || strip == 0) continue;
                var index = vertices.Count - 1;
                var previousRing = index - strips - 1;
                triangles.AddRange(new[] { previousRing - 1, previousRing, index, previousRing - 1, index, index - 1 });
            }
            return MeshFrom(vertices, triangles, colors);
        }

        private static Mesh MeshFrom(List<Vector3> vertices, List<int> triangles, List<Color> colors)
        {
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetColors(colors);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 关闭 Unity 预览场景并释放工作台私有材质和网格。
        /// </summary>
        public void Dispose()
        {
            _preview?.Cleanup();
            _preview = null;
            foreach (var material in _materials.Values) UnityEngine.Object.DestroyImmediate(material);
            _materials.Clear();
            if (_box != null) UnityEngine.Object.DestroyImmediate(_box);
            if (_sphere != null) UnityEngine.Object.DestroyImmediate(_sphere);
            _box = _sphere = null;
        }
    }
}
#endif
