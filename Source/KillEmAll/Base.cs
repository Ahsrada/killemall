using KillEmAll.Storage;
using System;
using Verse;

namespace KillEmAll
{
    partial class Base : Mod
    {
        public static Base Instance { get; private set; }

        public ExtendedDataStorage ExtendedDataStorage => Current.Game?.World?.GetComponent<ExtendedDataStorage>();

        public Base(ModContentPack content) : base(content)
        {
            Instance = this;
            try
            {
                new HarmonyLib.Harmony(content.PackageId).PatchAll(GetType().Assembly);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to apply Harmony patches for Kill'em All: {ex}");
            }
        }
    }
}
