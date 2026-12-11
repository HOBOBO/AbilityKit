using UnityEngine;

namespace NBC.ActionEditor
{
    public class SignalClipDraw : BasicClipDraw
    {
        protected override void OnDraw()
        {
            const float markerSize = 14f;
            var left = StartPosX - markerSize * 0.5f;
            if (StartPosX >= TrackRect.xMin && StartPosX <= TrackRect.xMax && TrackRect.width >= markerSize)
                left = Mathf.Clamp(left, TrackRect.xMin, TrackRect.xMax - markerSize);
            var offset = new Vector2(left - ClipRect.x, (ClipRect.height - markerSize) * 0.5f);
            ClipRect = new Rect(ClipRect.position + offset, new Vector2(markerSize, markerSize));
            ClipRealRect = new Rect(ClipRealRect.position + offset, ClipRect.size);

            var originalColor = GUI.color;
            var color = DrawnClip.GetColor();
            GUI.color = Select ? Color.Lerp(color, Color.white, 0.5f) : color;
            GUI.DrawTexture(ClipRect, Styles.SignalIcon, ScaleMode.ScaleToFit);
            GUI.color = originalColor;
            GUI.Label(ClipRect, new GUIContent(string.Empty, $"{DrawnClip.Info} · {DrawnClip.StartTime * 1000f:0.##} ms"), GUIStyle.none);
        }
    }
}
