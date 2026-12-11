using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using TUNING;

namespace ReservoirIntegration
{
    // Phase 1: native storage, deliberately finite. No original DLL is edited.
    public sealed class Mod : KMod.UserMod2
    {
        private static Harmony owner;
        public override void OnLoad(Harmony harmony)
        {
            owner = harmony;
            base.OnLoad(harmony);
            Debug.Log("[ReservoirIntegration] v0.2.7 safe bounded refill loaded");
        }
        internal static Harmony Owner { get { return owner; } }
    }

    internal static class Design
    {
        internal const string LiquidId = "XDRINetworkLiquidReservoir";
        internal const string GasId = "XDRINetworkGasReservoir";
        internal const float LiquidCapacity = 1000000f;
        internal const float GasCapacity = 100000f;
        internal static int Kind(Tag id)
        {
            if (id == (Tag)LiquidId || id == (Tag)"LiquidReservoir") return 2;
            if (id == (Tag)GasId || id == (Tag)"GasReservoir") return 1;
            return 0;
        }
        internal static int Kind(Storage s)
        {
            if (s == null) return 0;
            KPrefabID p = s.GetComponent<KPrefabID>();
            return p == null ? 0 : Kind(p.PrefabTag);
        }
        internal static BuildingDef Create(string id, bool liquid)
        {
            BuildingDef def = BuildingTemplates.CreateBuildingDef(id, liquid ? 2 : 5, 3,
                liquid ? "liquidreservoir_kanim" : "gasstorage_kanim", 100, 120f,
                BUILDINGS.CONSTRUCTION_MASS_KG.TIER4, MATERIALS.ALL_METALS, 800f,
                BuildLocationRule.OnFloor, BUILDINGS.DECOR.PENALTY.TIER1, NOISE_POLLUTION.NOISY.TIER0, 0.2f);
            def.InputConduitType = liquid ? ConduitType.Liquid : ConduitType.Gas;
            def.OutputConduitType = def.InputConduitType;
            def.Floodable = false;
            def.ViewMode = liquid ? OverlayModes.LiquidConduits.ID : OverlayModes.GasConduits.ID;
            def.AudioCategory = "HollowMetal";
            def.UtilityInputOffset = new CellOffset(1, 2);
            def.UtilityOutputOffset = new CellOffset(0, 0);
            def.LogicOutputPorts = new List<LogicPorts.Port> {
                LogicPorts.Port.OutputPort(SmartReservoir.PORT_ID, new CellOffset(0,0),
                    STRINGS.BUILDINGS.PREFABS.SMARTRESERVOIR.LOGIC_PORT,
                    STRINGS.BUILDINGS.PREFABS.SMARTRESERVOIR.LOGIC_PORT_ACTIVE,
                    STRINGS.BUILDINGS.PREFABS.SMARTRESERVOIR.LOGIC_PORT_INACTIVE,false,false)
            };
            GeneratedBuildings.RegisterWithOverlay(liquid ? OverlayScreen.LiquidVentIDs : OverlayScreen.GasVentIDs, id);
            def.AddSearchTerms(STRINGS.SEARCH_TERMS.STORAGE);
            return def;
        }
        internal static void Configure(GameObject go, bool liquid)
        {
            Storage s = go.GetComponent<Storage>();
            ConduitConsumer c = go.GetComponent<ConduitConsumer>();
            VirtualReserveState.Configure(go, liquid);
            NetworkHooks.EnsureEnrollment(go);
        }
        internal static void AddStrings(string id, string name, string desc, string effect)
        {
            string prefix = "STRINGS.BUILDINGS.PREFABS." + id.ToUpperInvariant();
            Strings.Add(prefix + ".NAME", STRINGS.UI.FormatAsLink(name, id));
            Strings.Add(prefix + ".DESC", desc);
            Strings.Add(prefix + ".EFFECT", effect);
        }
    }

    public sealed class NetworkLiquidReservoirConfig : LiquidReservoirConfig
    {
        public override BuildingDef CreateBuildingDef() { return Design.Create(Design.LiquidId, true); }
        public override void ConfigureBuildingTemplate(GameObject go, Tag prefab_tag)
        {
            base.ConfigureBuildingTemplate(go, prefab_tag);
            Design.Configure(go, true);
        }
    }
    public sealed class NetworkGasReservoirConfig : GasReservoirConfig
    {
        public override BuildingDef CreateBuildingDef() { return Design.Create(Design.GasId, false); }
        public override void ConfigureBuildingTemplate(GameObject go, Tag prefab_tag)
        {
            base.ConfigureBuildingTemplate(go, prefab_tag);
            Design.Configure(go, false);
        }
    }

    [HarmonyPatch(typeof(GeneratedBuildings), "LoadGeneratedBuildings")]
    internal static class PlanPatch
    {
        private static void Prefix()
        {
            Design.AddStrings(Design.LiquidId, "网络无限储液库 (测试版)",
                "独立网络液体储罐，使用原生储存与管道组件。",
                "单一液体虚拟库存，物理缓冲 8192 kg 起。库存清空后才能拆除。");
            Design.AddStrings(Design.GasId, "网络无限储气库 (测试版)",
                "独立网络气体储罐，使用原生储存与管道组件。",
                "单一气体虚拟库存，物理缓冲 8192 kg 起。库存清空后才能拆除。");
            ModUtil.AddBuildingToPlanScreen("Base", Design.LiquidId);
            ModUtil.AddBuildingToPlanScreen("Base", Design.GasId);
            NetworkHooks.TryInstall();
        }
    }

    [HarmonyPatch(typeof(Db), "Initialize")]
    internal static class TechPatch
    {
        private static void Postfix()
        {
            Tech liquid = Db.Get().Techs.Get("ImprovedLiquidPiping");
            Tech gas = Db.Get().Techs.Get("HVAC");
            if (liquid != null && !liquid.unlockedItemIDs.Contains(Design.LiquidId))
                liquid.unlockedItemIDs.Add(Design.LiquidId);
            if (gas != null && !gas.unlockedItemIDs.Contains(Design.GasId))
                gas.unlockedItemIDs.Add(Design.GasId);
        }
    }

    // Third-party API is only used after all enabled mod assemblies are loaded.
    // Existing standard reservoirs remain unchanged except for network capability classification.
    internal static class NetworkHooks
    {
        private static bool installed;
        private static MethodInfo addEnrollment;
        internal static void EnsureEnrollment(GameObject go)
        {
            if (go != null && addEnrollment != null) addEnrollment.Invoke(null, new object[] { go });
        }
        internal static void TryInstall()
        {
            if (installed) return;
            Assembly sn = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "StorageNetwork") { sn = a; break; }
            if (sn == null) { Debug.LogWarning("[ReservoirIntegration] StorageNetwork missing; tanks remain pipe-only."); return; }
            try { InstallLoaded(sn); installed = true; Debug.Log("[ReservoirIntegration] StorageNetwork integration patches installed; passive reservoir online fix active"); }
            catch (Exception e) { Debug.LogError("[ReservoirIntegration] integration setup failed: " + e); }
        }
        private static MethodInfo Require(Assembly a, string type, string method, Type[] args)
        {
            Type t = a.GetType(type, true);
            MethodInfo m = AccessTools.Method(t, method, args);
            if (m == null) throw new MissingMethodException(type, method);
            return m;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallLoaded(Assembly sn)
        {
            string core = "StorageNetwork.Core.";
            MethodInfo flags = Require(sn, core+"StorageNetworkInterfaceResolver", "GetStorageFlags", new Type[]{typeof(Storage)});
            MethodInfo liquidPrefab = Require(sn, core+"StorageRuntimeDescriptor","IsLiquidServerPrefab",new Type[]{typeof(Tag)});
            MethodInfo gasPrefab = Require(sn, core+"StorageRuntimeDescriptor","IsGasServerPrefab",new Type[]{typeof(Tag)});
            MethodInfo liquidRule = Require(sn, core+"StorageNetworkStorageRules","IsLiquidStorageServer",new Type[]{typeof(Storage)});
            MethodInfo gasRule = Require(sn, core+"StorageNetworkStorageRules","IsGasStorageServer",new Type[]{typeof(Storage)});
            MethodInfo online = Require(sn, core+"StorageNetworkStorageRules","IsModStorageOnline",new Type[]{typeof(Storage)});
            addEnrollment = Require(sn, "StorageNetwork.Gameplay.StorageNetworkEnrollmentInstaller","AddPlainStorageEnrollment",new Type[]{typeof(GameObject)});
            Harmony h = Mod.Owner;
            h.Patch(flags, postfix:new HarmonyMethod(typeof(FlagsPatch), "Postfix"));
            h.Patch(liquidPrefab, postfix:new HarmonyMethod(typeof(NetworkHooks),"LiquidPrefab"));
            h.Patch(gasPrefab, postfix:new HarmonyMethod(typeof(NetworkHooks),"GasPrefab"));
            h.Patch(liquidRule, postfix:new HarmonyMethod(typeof(NetworkHooks),"LiquidRule"));
            h.Patch(gasRule, postfix:new HarmonyMethod(typeof(NetworkHooks),"GasRule"));
            h.Patch(online, postfix:new HarmonyMethod(typeof(FlagsPatch),"OnlinePostfix"));
            VirtualNetworkHooks.Install(sn,h);
            PortInventoryDisplay.Install(sn,h);
            ServerPriorityHooks.Install(sn,h);
            SingleElementTransferGuard.Install(sn,h);
            WholeTransferUI.Install(sn,h);
            NativeCopySettingsFix.Install(sn,h);
        }
        private static void LiquidPrefab(Tag __0, ref bool __result) { if (Design.Kind(__0)==2) __result=true; }
        private static void GasPrefab(Tag __0, ref bool __result) { if (Design.Kind(__0)==1) __result=true; }
        private static void LiquidRule(Storage __0, ref bool __result) { if (Design.Kind(__0)==2) __result=true; }
        private static void GasRule(Storage __0, ref bool __result) { if (Design.Kind(__0)==1) __result=true; }
    }
    internal static class FlagsPatch
    {
        // Passive reservoirs have no server power requirement. Their pipe Operational
        // state is independent of remote inventory access. Only opted-in tanks qualify.
        internal static void OnlinePostfix(Storage __0, ref bool __result)
        {
            if (Design.Kind(__0)==0) return;
            var e = __0.GetComponent<StorageNetwork.Components.StorageNetworkEnrollment>();
            if (e != null && e.IsStorageNetworkIncluded())
                __result = true;
        }
        internal static void Postfix(Storage __0, ref StorageNetwork.API.StorageNetworkStorageFlags __result)
        {
            if (Design.Kind(__0)==0) return;
            // Do not stamp a permanent network tag: enrollment is reversible and serialized by StorageNetwork.
            StorageNetwork.Components.StorageNetworkEnrollment e =
                __0.GetComponent<StorageNetwork.Components.StorageNetworkEnrollment>();
            if (e != null && e.IsStorageNetworkIncluded())
                __result |= StorageNetwork.API.StorageNetworkStorageFlags.NetworkStorage |
                            StorageNetwork.API.StorageNetworkStorageFlags.ServerStorage;
        }
    }
}
