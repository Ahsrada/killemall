using KillEmAll.Storage;
using System;
using Verse;

namespace KillEmAll
{
    partial class Base : Mod
    {
        public static Base Instance { get; private set; }

        // A Mod survives returning to the main menu. Don't retain a previous save's world.
        private System.WeakReference<ExtendedDataStorage> cachedStorage;

        public ExtendedDataStorage ExtendedDataStorage
        {
            get
            {
                var world = Current.Game?.World;
                if (world == null)
                    return null;
                if (cachedStorage != null && cachedStorage.TryGetTarget(out var data) && data.world == world)
                    return data;

                data = world.GetComponent<ExtendedDataStorage>();
                if (data != null)
                    cachedStorage = new System.WeakReference<ExtendedDataStorage>(data);
                return data;
            }
        }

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
