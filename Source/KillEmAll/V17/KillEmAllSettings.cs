using UnityEngine;
using Verse;

namespace KillEmAll;

public sealed class KillEmAllSettings : ModSettings
{
    public const int MaxRadius = 100;
    private const int DefaultRadius = 30;

    public bool AutoDraftEnabled = true;
    public bool DraftOnRaidAssault;
    public bool DefendOnAutoDraft;
    public bool EvadeHazards = true;
    public int Radius = DefaultRadius;

    internal bool RaidAssaultEnabled => AutoDraftEnabled && DraftOnRaidAssault;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref AutoDraftEnabled, "autoDraftEnabled", true);
        Scribe_Values.Look(ref DraftOnRaidAssault, "draftOnRaidAssault", false);
        Scribe_Values.Look(ref DefendOnAutoDraft, "defendOnAutoDraft", false);
        Scribe_Values.Look(ref EvadeHazards, "evadeHazards", true);
        Scribe_Values.Look(ref Radius, "autoDraftRadius", DefaultRadius);
        Radius = Mathf.Clamp(Radius, 0, MaxRadius);
    }
}

partial class Base
{
    internal static KillEmAllSettings Settings => Instance.GetSettings<KillEmAllSettings>();

    public override string SettingsCategory() => Content.Name;

    public override void DoSettingsWindowContents(Rect inRect)
    {
        KillEmAllSettings settings = Settings;
        bool raidAssaultWasEnabled = settings.RaidAssaultEnabled;
        const float iconSize = 36f;
        Widgets.DrawTextureFitted(new Rect(inRect.x, inRect.y, iconSize, iconSize), Content.ModMetaData.Icon, 1f);
        inRect.xMin += iconSize + 8f;

        var list = new Listing_Standard();
        list.Begin(inRect);
        list.CheckboxLabeled("KEA_Settings_AutoDraft".Translate(), ref settings.AutoDraftEnabled,
            "KEA_Settings_AutoDraftTip".Translate());
        if (settings.AutoDraftEnabled)
        {
            list.Label("KEA_Settings_Radius".Translate(settings.Radius));
            settings.Radius = Mathf.RoundToInt(list.Slider(settings.Radius, 0f, KillEmAllSettings.MaxRadius));
            list.CheckboxLabeled("KEA_Settings_DraftOnRaidAssault".Translate(), ref settings.DraftOnRaidAssault,
                "KEA_Settings_DraftOnRaidAssaultTip".Translate());
            list.Gap();
            list.Label("KEA_Settings_AutoDraftOrder".Translate());
            if (list.RadioButton("KEA_Settings_Assault".Translate(), !settings.DefendOnAutoDraft))
                settings.DefendOnAutoDraft = false;
            if (list.RadioButton("KEA_Settings_Defend".Translate(), settings.DefendOnAutoDraft))
                settings.DefendOnAutoDraft = true;
            if (settings.DefendOnAutoDraft)
                list.Label("KEA_Settings_DefenseAreaHint".Translate());
        }
        list.Gap();
        list.CheckboxLabeled("KEA_Settings_EvadeHazards".Translate(), ref settings.EvadeHazards,
            "KEA_Settings_EvadeHazardsTip".Translate());
        list.End();

        if (raidAssaultWasEnabled != settings.RaidAssaultEnabled && Find.Maps is { } maps)
            foreach (Map map in maps)
                map.GetComponent<AutoDraftMap>()?.RefreshRaidAssaults();
    }
}
