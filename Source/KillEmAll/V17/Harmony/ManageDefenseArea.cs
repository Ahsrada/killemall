using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace KillEmAll.Harmony;

[StaticConstructorOnStartup]
[HarmonyPatch(typeof(Dialog_ManageAreas), "DoAreaRow")]
internal static class ManageDefenseArea
{
    private static readonly Texture2D Shield = ContentFinder<Texture2D>.Get("UI/KillEmAll_DefenseArea");
    private static readonly Color SelectedColor = new(1f, 0.78f, 0.38f);

    private static void Prefix(ref Rect rect, Area area)
    {
        const float size = 24f;
        var button = new Rect(rect.x, rect.y, size, size);
        rect.xMin += size + 4f;
        if (area is not Area_Allowed allowed)
            return;

        var defense = area.Map.GetComponent<AutoDraftMap>();
        bool selected = defense.DefenseArea == allowed;
        if (selected)
            Widgets.DrawHighlightSelected(button);
        string tip = selected ? "KEA_DefenseArea_Clear" : "KEA_DefenseArea_Select";
        if (Widgets.ButtonImage(button, Shield, selected ? SelectedColor : Color.gray, Color.white,
                tooltip: tip.Translate()))
            defense.ToggleDefenseArea(allowed);
    }
}
