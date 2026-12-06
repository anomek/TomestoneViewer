using System.Numerics;
using System.Runtime.InteropServices;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace TomestoneViewer.PfRadar;

// other plugins may pin their own overlay to the same corner of party finder window,
// all plugins share one imgui context, so their windows can be seen and stacked under.
// only windows sitting exactly on the corner count, so one that already moved aside doesn't push back
internal static unsafe class PfRadarAnchor
{
    private const float Tolerance = 8;
    private const string OwnWindowMarker = "##TomestoneViewer";

    // native ui shows main thread's state a frame late, so the anchor from previous frame matches what's on screen
    private static (int Frame, Vector2 Anchor) current;
    private static (int Frame, Vector2 Anchor) previous;

    internal static void SetNextWindowPos()
    {
        var addon = Service.GameGui.GetAddonByName(PfRadarFeature.DetailAddonName);
        if (addon.IsNull)
        {
            return;
        }

        var anchor = Delayed(ImGuiHelpers.MainViewport.Pos + addon.Position + new Vector2(addon.ScaledWidth, 0));
        ImGui.SetNextWindowPos(new Vector2(anchor.X, StackBottom(anchor)));
    }

    // several windows may ask in the same frame, each frame shifts the history only once
    private static Vector2 Delayed(Vector2 anchor)
    {
        var frame = ImGui.GetFrameCount();
        if (current.Frame != frame)
        {
            previous = current;
        }

        current = (frame, anchor);

        // window just appeared, nothing older to show
        return previous.Frame == frame - 1 ? previous.Anchor : anchor;
    }

    // follows windows already stacked under each other, so this one goes under the last of them
    private static float StackBottom(Vector2 anchor)
    {
        var context = ImGui.GetCurrentContext();
        var windows = context.Windows;
        var spot = anchor;
        for (var step = 0; step < windows.Size; step++)
        {
            var bottom = spot.Y;
            for (var i = 0; i < windows.Size; i++)
            {
                var window = windows[i];
                if (IsOnAnchor(window, spot, context.FrameCount))
                {
                    bottom = float.Max(bottom, window.Pos.Y + window.Size.Y);
                }
            }

            if (bottom == spot.Y)
            {
                break;
            }

            spot.Y = bottom;
        }

        return spot.Y;
    }

    private static bool IsOnAnchor(ImGuiWindowPtr window, Vector2 anchor, int frame)
    {
        // drawn this or previous frame, depending on whether its plugin draws before or after this one
        if (window.IsNull || window.Hidden || window.LastFrameActive < frame - 1
            || window.Size.X <= 0 || window.Size.Y <= 0
            || (window.Flags & (ImGuiWindowFlags.ChildWindow | ImGuiWindowFlags.Tooltip | ImGuiWindowFlags.Popup)) != 0)
        {
            return false;
        }

        if (float.Abs(window.Pos.X - anchor.X) > Tolerance || float.Abs(window.Pos.Y - anchor.Y) > Tolerance)
        {
            return false;
        }

        var name = Marshal.PtrToStringUTF8((nint)window.Name);
        return name != null && !name.Contains(OwnWindowMarker);
    }
}
