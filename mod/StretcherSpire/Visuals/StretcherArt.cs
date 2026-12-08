using System;
using Godot;

namespace StretcherSpire.VisualArt;

/// <summary>
/// A stretcher drawn with plain Godot shapes (no image files): a soft shadow on the ground, two wooden poles seen slightly
/// from above (the far one higher, the near one lower) and canvas cloth between them. Built as two nodes so the near pole
/// can be drawn over the body lying on it.
/// </summary>
internal static class StretcherArt
{
    internal const string BackName = "SS_StretcherBack";
    internal const string FrontName = "SS_StretcherFront";

    /// <summary>
    /// Builds the stretcher in the creature's visuals space. <paramref name="x0"/>..<paramref name="x1"/> are the pole ends,
    /// <paramref name="clothHalf"/> half the cloth's length around <paramref name="cx"/>, <paramref name="y"/> the poles'
    /// centre line and <paramref name="groundY"/> where the shadow sits.
    /// </summary>
    internal static (Node2D back, Node2D front) Build(float x0, float x1, float cx, float clothHalf, float y, float groundY)
    {
        float depth = VisualsConfig.ClothDepth, w = VisualsConfig.PoleWidth;
        float yFar = y - depth * 0.5f, yNear = y + depth * 0.5f;
        float c0 = Math.Max(x0, cx - clothHalf), c1 = Math.Min(x1, cx + clothHalf);

        var back = new Node2D { Name = BackName };
        // Shadow: a flat ellipse under the stretcher.
        float sx = (x1 - x0) * 0.5f, sh = Math.Max(2f, VisualsConfig.ShadowHeight);
        back.AddChild(new Polygon2D { Polygon = Ellipse((x0 + x1) * 0.5f, groundY, sx, sh * 0.5f, 28), Color = VisualsConfig.ShadowColor });
        back.AddChild(Pole(x0, x1, yFar, w));
        // Cloth: a slightly sagging band between the poles, with a darker edge.
        var cloth = new Vector2[]
        {
            new(c0, yFar), new(c1, yFar), new(c1, yNear), new((c0 + c1) * 0.5f, yNear + depth * 0.12f), new(c0, yNear),
        };
        back.AddChild(new Polygon2D { Polygon = cloth, Color = VisualsConfig.ClothColor });
        back.AddChild(new Line2D
        {
            Points = new[] { cloth[0], cloth[1], cloth[2], cloth[3], cloth[4], cloth[0] },
            Width = 2.5f,
            DefaultColor = VisualsConfig.ClothEdgeColor,
            JointMode = Line2D.LineJointMode.Round,
        });
        // Cross bars at both cloth ends.
        back.AddChild(new Line2D { Points = new[] { new Vector2(c0, yFar), new Vector2(c0, yNear) }, Width = w * 0.7f, DefaultColor = VisualsConfig.PoleEndColor });
        back.AddChild(new Line2D { Points = new[] { new Vector2(c1, yFar), new Vector2(c1, yNear) }, Width = w * 0.7f, DefaultColor = VisualsConfig.PoleEndColor });

        var front = new Node2D { Name = FrontName };
        front.AddChild(Pole(x0, x1, yNear, w));
        return (back, front);
    }

    private static Node2D Pole(float x0, float x1, float y, float w)
    {
        var pole = new Node2D();
        pole.AddChild(new Line2D
        {
            Points = new[] { new Vector2(x0, y), new Vector2(x1, y) },
            Width = w,
            DefaultColor = VisualsConfig.PoleColor,
            BeginCapMode = Line2D.LineCapMode.Round,
            EndCapMode = Line2D.LineCapMode.Round,
        });
        // Darker grips at the ends.
        float grip = Math.Min(18f, (x1 - x0) * 0.1f);
        pole.AddChild(new Line2D { Points = new[] { new Vector2(x0, y), new Vector2(x0 + grip, y) }, Width = w + 1f, DefaultColor = VisualsConfig.PoleEndColor, BeginCapMode = Line2D.LineCapMode.Round });
        pole.AddChild(new Line2D { Points = new[] { new Vector2(x1 - grip, y), new Vector2(x1, y) }, Width = w + 1f, DefaultColor = VisualsConfig.PoleEndColor, EndCapMode = Line2D.LineCapMode.Round });
        return pole;
    }

    private static Vector2[] Ellipse(float cx, float cy, float rx, float ry, int n)
    {
        var pts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Tau * i / n;
            pts[i] = new Vector2(cx + rx * Mathf.Cos(a), cy + ry * Mathf.Sin(a));
        }
        return pts;
    }
}
