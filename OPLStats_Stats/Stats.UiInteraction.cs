using System;
using System.Collections.Generic;
using Codebase;
using HarmonyLib;
using UnityEngine.UIElements;

namespace OPLStats_Stats;

public partial class Stats
{
    private static BoxscoreOverlayView _boxscoreOverlayView;
    private static VisualElement _activeScoreboardTooltip;
    private static VisualElement _activeTooltipAnchor;
    private static IVisualElementScheduledItem _tooltipPositionTask;
    private static IVisualElementScheduledItem _tooltipVisibilityTask;
    private static IVisualElementScheduledItem _teamTooltipSetupTask;
    private static VisualElement _teamTooltipSetupRoot;
    private static readonly Dictionary<PlayerTeam, Label> _teamTooltipAnchors = new Dictionary<PlayerTeam, Label>();

    private static void HideScoreboardTooltip(VisualElement tooltip)
    {
        if (tooltip == null) return;
        StopTooltipRefresh(tooltip);
        tooltip.style.display = DisplayStyle.None;
        if (!ReferenceEquals(_activeScoreboardTooltip, tooltip)) return;
        _tooltipPositionTask?.Pause();
        _tooltipVisibilityTask?.Pause();
        _tooltipPositionTask = null;
        _tooltipVisibilityTask = null;
        _activeScoreboardTooltip = null;
        _activeTooltipAnchor = null;
    }

    private static void ShowScoreboardTooltip(VisualElement tooltip, VisualElement anchor, Action update, Action position)
    {
        if (!_scoreboardUiEnabled || !IsClientStatsUiAuthorized() || !IsScoreboardCurrentlyVisible()
            || tooltip.parent == null || anchor.panel == null) return;
        if (ReferenceEquals(_activeScoreboardTooltip, tooltip) && ReferenceEquals(_activeTooltipAnchor, anchor)) return;
        HideScoreboardTooltip(_activeScoreboardTooltip);
        _activeScoreboardTooltip = tooltip;
        _activeTooltipAnchor = anchor;
        _tooltipsAlreadyHidden = false;
        update();
        tooltip.style.visibility = Visibility.Hidden;
        tooltip.style.display = DisplayStyle.Flex;
        tooltip.BringToFront();
        position();
        _tooltipPositionTask = tooltip.schedule.Execute(() =>
        {
            _tooltipPositionTask = null;
            if (!ReferenceEquals(_activeScoreboardTooltip, tooltip) || !IsScoreboardCurrentlyVisible()) return;
            position();
            tooltip.style.visibility = Visibility.Visible;
        });
        _tooltipVisibilityTask = tooltip.schedule.Execute(() =>
        {
            if (!ReferenceEquals(_activeScoreboardTooltip, tooltip) || !IsScoreboardCurrentlyVisible()
                || anchor.panel == null || tooltip.panel != anchor.panel || anchor.resolvedStyle.display == DisplayStyle.None
                || anchor.resolvedStyle.visibility != Visibility.Visible || anchor.worldBound.width <= 0f || anchor.worldBound.height <= 0f)
                HideScoreboardTooltip(tooltip);
        }).Every(100);
    }

    private static void RegisterScoreboardTooltipHoverCallbacks(VisualElement tooltip, VisualElement anchor, Action show, Action position)
    {
        RegisterTooltipCallback<PointerEnterEvent>(tooltip, anchor, _ => show());
        RegisterTooltipCallback<PointerLeaveEvent>(tooltip, anchor, _ => HideScoreboardTooltip(tooltip));
        RegisterTooltipCallback<DetachFromPanelEvent>(tooltip, anchor, _ => HideScoreboardTooltip(tooltip));
        RegisterTooltipCallback<DetachFromPanelEvent>(tooltip, tooltip, _ => HideScoreboardTooltip(tooltip));
        RegisterTooltipCallback<GeometryChangedEvent>(tooltip, tooltip, _ =>
        {
            if (ReferenceEquals(_activeScoreboardTooltip, tooltip) && IsScoreboardCurrentlyVisible()) position();
        });
        RegisterTooltipCallback<GeometryChangedEvent>(tooltip, anchor, _ =>
        {
            if (ReferenceEquals(_activeScoreboardTooltip, tooltip) && IsScoreboardCurrentlyVisible()) position();
        });
    }

    [HarmonyPatch(typeof(CurrentUIView), "ApplyVisibility")]
    public static class UIView_ApplyVisibility_TooltipCleanup_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(CurrentUIView __instance)
        {
            if (__instance is CurrentUIScoreboard && !__instance.IsVisible)
                HideVisibleScoreboardTooltips(clearHoveredRows: true);
        }
    }
}
