using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSerialization;
using UnityEngine;

namespace ReservoirIntegration
{
    public enum PortPreference { Original=0, InfiniteFirst=1, NativeServerFirst=2 }
    public static class PortPriorityPolicy
    {
        public static int Rank(PortPreference pref,int kind)
        {
            if(pref==PortPreference.InfiniteFirst) return kind==1?0:kind==2?1:2;
            if(pref==PortPreference.NativeServerFirst) return kind==2?0:kind==1?1:2;
            return 0;
        }
        public static List<T> Ordered<T>(IEnumerable<T> input,PortPreference pref,Func<T,int> classify)
        {
            List<T>[] buckets={new List<T>(),new List<T>(),new List<T>()};
            foreach(T x in input) buckets[Rank(pref,classify(x))].Add(x);
            buckets[0].AddRange(buckets[1]); buckets[0].AddRange(buckets[2]);
            return buckets[0];
        }
    }
    [SerializationConfig(MemberSerialization.OptIn)]
    public sealed class PortPriorityState : KMonoBehaviour
    {
        [Serialize] private int preference = (int)PortPreference.InfiniteFirst;
        public PortPreference Preference
        {
            get { return preference==1?PortPreference.InfiniteFirst:preference==2?PortPreference.NativeServerFirst:PortPreference.Original; }
            set { preference=(int)value; }
        }
    }

    internal static class ServerPriorityHooks
    {
        private static readonly string[] PortNames={"LiquidInputPortIngress","GasInputPortIngress","LiquidOutputPortEgress","GasOutputPortEgress"};
        private static readonly string[] ConfigNames={"StorageNetworkLiquidInputPortConfig","StorageNetworkGasInputPortConfig","StorageNetworkLiquidOutputPortConfig","StorageNetworkGasOutputPortConfig"};
        private static Type[] ports;
        private static MethodInfo collect,showPicker;
        private static PropertyInfo snapshotStorages,optionSelected,optionClick,optionTitle,optionDetails;
        private static ConstructorInfo optionConstructor;
        private static Dictionary<MethodBase,MethodInfo> nativeFind=new Dictionary<MethodBase,MethodInfo>();
        [ThreadStatic] private static PortPreference outputPreference;
        private static bool logged;
        private static BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        private static HarmonyMethod Hook(string name) { return new HarmonyMethod(typeof(ServerPriorityHooks),name); }
        private static MethodInfo Require(Type t,string name,params Type[] args)
        {
            MethodInfo m=AccessTools.Method(t,name,args);
            if(m==null) throw new MissingMethodException(t.FullName,name);
            return m;
        }
        internal static void Install(Assembly a,Harmony h)
        {
            Type selector=a.GetType("StorageNetwork.Services.StorageTargetSelector",true);
            Type collector=a.GetType("StorageNetwork.Core.StorageSceneCollector",true);
            Type snapshot=a.GetType("StorageNetwork.Core.StorageSceneLightweightSnapshot",true);
            Type transfer=a.GetType("StorageNetwork.Services.NetworkStorageTransferService",true);
            Type sourceIndex=a.GetType("StorageNetwork.Services.StorageNetworkSourceIndexService",true);
            Type panel=a.GetType("StorageNetwork.UI.StorageNetworkPanel",true);
            Type pickerOption=a.GetType("StorageNetwork.UI.ProductionPickerOption",true);
            Type list=typeof(List<>).MakeGenericType(pickerOption);
            Type baseConfig=a.GetType("StorageNetwork.Buildings.StorageNetworkPortBuildingBase",true);
            Type text=a.GetType("StorageNetwork.UI.StorageNetworkProductionSettingsText",true);
            collect=Require(collector,"CollectLightweightForWorld",typeof(int),typeof(bool));
            snapshotStorages=snapshot.GetProperty("Storages",All);
            showPicker=Require(panel,"ShowProductionPicker",typeof(string),list,typeof(bool),typeof(string),typeof(string));
            optionConstructor=pickerOption.GetConstructor(new Type[]{typeof(string),typeof(string),typeof(bool),typeof(System.Action)});
            optionSelected=pickerOption.GetProperty("Selected",All);
            optionClick=pickerOption.GetProperty("OnClick",All);
            optionTitle=pickerOption.GetProperty("Title",All);
            optionDetails=pickerOption.GetProperty("Details",All);
            if(snapshotStorages==null || optionConstructor==null || optionSelected==null || optionClick==null || optionTitle==null || optionDetails==null)
                throw new MissingMemberException("priority picker API");
            ports=new Type[4];
            MethodInfo[] pickers=new MethodInfo[4], labels=new MethodInfo[4], statuses=new MethodInfo[4];
            for(int i=0;i<4;i++)
            {
                ports[i]=a.GetType("StorageNetwork.Components.StorageNetwork"+PortNames[i],true);
                pickers[i]=Require(panel,i<2?"ShowInputPortStorePicker":"ShowOutputPortSourcePicker",typeof(Storage),ports[i]);
                labels[i]=Require(panel,i<2?"GetInputPortStoreModeName":"GetOutputPortSourceModeName",ports[i]);
                statuses[i]=Require(ports[i],i<2?"GetInputStoreModeStatusText":"GetSourceModeStatusText");
            }
            MethodInfo config=Require(baseConfig,"DoPostConfigureComplete",typeof(GameObject));
            MethodInfo output=AccessTools.Method(transfer,"TransferAnyElementStateFromNetworkToStorage");
            MethodInfo sources=AccessTools.Method(sourceIndex,"FillSourceStorages");
            MethodInfo details=Require(text,"FormatStorageOptionDetails",typeof(Storage));
            if(output==null || sources==null) throw new MissingMethodException("transfer priority APIs");
            foreach(MethodInfo m in selector.GetMethods(All))
            {
                ParameterInfo[] p=m.GetParameters();
                if(m.Name!="FindOutputTarget" || p.Length!=7 || p[0].ParameterType!=typeof(GameObject) || p[3].ParameterType!=typeof(Storage)) continue;
                MethodInfo n=Require(selector,"FindNativeOutputTargetInStorages",typeof(GameObject),p[1].ParameterType,
                    typeof(HashSet<Storage>),typeof(IEnumerable<Storage>),typeof(int),typeof(Storage),typeof(bool));
                nativeFind.Add(m,n);
            }
            if(nativeFind.Count!=2) throw new MissingMethodException("automatic fluid target overloads");
            h.Patch(config,postfix:Hook("AddPortState"));
            for(int i=0;i<4;i++)
            {
                h.Patch(pickers[i],transpiler:Hook("PickerInjection"));
                h.Patch(labels[i],postfix:Hook("ModeLabel"));
                h.Patch(statuses[i],postfix:Hook("ModeStatus"));
            }
            foreach(MethodBase m in nativeFind.Keys) h.Patch(m,prefix:Hook("PreferInput"));
            h.Patch(output,prefix:Hook("OutputScope"),finalizer:Hook("EndOutputScope"));
            h.Patch(sources,postfix:Hook("PreferOutput"));
            h.Patch(details,prefix:Hook("StorageDetails"));
            Debug.Log("[ReservoirIntegration] v0.2.2 port preference patches installed");
        }
        private static void AddPortState(object __instance,GameObject __0)
        {
            if(__instance==null || __0==null) return;
            string name=__instance.GetType().Name;
            foreach(string n in ConfigNames) if(name==n){__0.AddOrGet<PortPriorityState>();return;}
        }
        private static int PortIndex(Component port)
        {
            if(port==null || ports==null) return -1;
            for(int i=0;i<ports.Length;i++) if(ports[i].IsInstanceOfType(port)) return i;
            return -1;
        }
        private static Component GetPort(Storage s,bool input)
        {
            if(s==null || ports==null) return null;
            int first=input?0:2;
            for(int i=first;i<first+2;i++)
            {
                Component c=s.GetComponent(ports[i]);
                if(c!=null) return c;
            }
            return null;
        }
        private static bool IsAuto(Component c)
        {
            int i=PortIndex(c); if(i<0) return false;
            PropertyInfo p=c.GetType().GetProperty(i<2?"CurrentInputStoreMode":"CurrentSourceMode",All);
            return p!=null && Convert.ToInt32(p.GetValue(c,null))==0;
        }
        private static PortPreference Preference(Storage s,bool input)
        {
            Component c=GetPort(s,input);
            if(!IsAuto(c)) return PortPreference.Original;
            PortPriorityState state=c.GetComponent<PortPriorityState>();
            return state==null?PortPreference.Original:state.Preference;
        }
        private static int Classify(Storage s)
        {
            if(s==null) return 0;
            if(VirtualReserveState.Get(s)!=null) return 1;
            KPrefabID k=s.GetComponent<KPrefabID>();
            if(k==null) return 0;
            Tag t=k.PrefabTag;
            foreach(string size in new string[]{"Small","Medium","Large"})
            {
                if(t==(Tag)("StorageNetwork"+size+"LiquidServer") || t==(Tag)("StorageNetwork"+size+"GasServer")) return 2;
            }
            return 0;
        }
        private static void Warn(Exception e)
        {
            if(!logged){logged=true;Debug.LogWarning("[ReservoirIntegration] server priority fallback: "+e);}
        }

        // For automatic input, use the original native candidate selector on each
        // preference tier. Eligibility, reservations, same-element checks, capacity
        // and world reachability remain native. No synthetic capacity or cache edits.
        private static bool PreferInput(MethodBase __originalMethod,object[] __args,ref Storage __result)
        {
            if(__args[3]!=null || __args[4]!=null) return true;
            Storage source=__args[6] as Storage;
            int world=(int)__args[5];
            if(source==null || world<0) return true;
            PortPreference pref=Preference(source,true);
            if(pref==PortPreference.Original) return true;
            GameObject item=__args[0] as GameObject;
            PrimaryElement pe=item==null?null:item.GetComponent<PrimaryElement>();
            if(pe==null || pe.Element==null || !(pe.Element.IsLiquid || pe.Element.IsGas)) return true;
            try
            {
                object snap=collect.Invoke(null,new object[]{world,true});
                IEnumerable<Storage> all=snapshotStorages.GetValue(snap,null) as IEnumerable<Storage>;
                if(all==null) return true;
                List<Storage>[] tiers={new List<Storage>(),new List<Storage>()};
                foreach(Storage s in all)
                {
                    if(s==null) continue;
                    int rank=PortPriorityPolicy.Rank(pref,Classify(s));
                    if(rank<2) tiers[rank].Add(s);
                }
                for(int i=0;i<tiers.Length;i++)
                {
                    if(tiers[i].Count==0) continue;
                    Storage selected=nativeFind[__originalMethod].Invoke(null,new object[]{
                        item,__args[1],__args[2],tiers[i],world,source,false}) as Storage;
                    if(selected!=null) { __result=selected;return false; }
                }
            }
            catch(Exception e){Warn(e);}
            return true; // native fallback includes ordinary reservoirs and other valid servers
        }
        // Scope the ordering to real automatic gas/liquid egress only.
        private static void OutputScope(Storage __0,Storage __3,ref PortPreference __state)
        {
            __state=outputPreference;
            outputPreference=__3==null?Preference(__0,false):PortPreference.Original;
        }
        private static Exception EndOutputScope(Exception __exception,PortPreference __state)
        { outputPreference=__state;return __exception; }
        private static void PreferOutput(Storage __4,List<Storage> __5)
        {
            if(outputPreference==PortPreference.Original || __4!=null || __5==null || __5.Count<2) return;
            List<Storage> ordered=PortPriorityPolicy.Ordered(__5,outputPreference,Classify);
            __5.Clear();__5.AddRange(ordered);
        }

        private static string PreferenceName(PortPreference p)
        { return p==PortPreference.InfiniteFirst?"优先无限储库":p==PortPreference.NativeServerFirst?"优先网络原生服务器":"原有策略"; }
        private static string AutomaticTitle(PortPreference p) { return "自动选择："+PreferenceName(p); }
        private static void ModeLabel(Component __0,ref string __result)
        {
            if(!IsAuto(__0)) return;
            PortPriorityState s=__0.GetComponent<PortPriorityState>();
            if(s!=null && s.Preference!=PortPreference.Original) __result=AutomaticTitle(s.Preference);
        }
        private static void ModeStatus(Component __instance,ref string __result) { ModeLabel(__instance,ref __result); }

        private static IEnumerable<CodeInstruction> PickerInjection(IEnumerable<CodeInstruction> code)
        {
            MethodInfo wrapper=AccessTools.Method(typeof(ServerPriorityHooks),"ShowPriorityPicker");
            int count=0;
            foreach(CodeInstruction i in code)
            {
                if((i.opcode==OpCodes.Call || i.opcode==OpCodes.Callvirt) && Equals(i.operand,showPicker))
                {
                    CodeInstruction owner=new CodeInstruction(OpCodes.Ldarg_1);
                    owner.labels.AddRange(i.labels);i.labels.Clear();
                    owner.blocks.AddRange(i.blocks);i.blocks.Clear();
                    yield return owner;
                    yield return new CodeInstruction(OpCodes.Ldarg_2);
                    i.opcode=OpCodes.Call;i.operand=wrapper;count++;
                }
                yield return i;
            }
            if(count!=1) throw new InvalidOperationException("priority picker call count "+count);
        }
        public static void ShowPriorityPicker(object panel,string title,IList options,bool flag,string a,string b,Storage owner,Component port)
        {
            if(options!=null && options.Count>0 && port!=null)
            {
                try
                {
                    PortPriorityState state=port.GetComponent<PortPriorityState>();
                    if(state!=null)
                    {
                        object original=options[0];
                        bool selected=(bool)optionSelected.GetValue(original,null);
                        System.Action auto=(System.Action)optionClick.GetValue(original,null);
                        string originalTitle=(string)optionTitle.GetValue(original,null);
                        string originalDetails=(string)optionDetails.GetValue(original,null);
                        object[] newOptions=new object[3];
                        for(int i=0;i<3;i++)
                        {
                            PortPreference pref=(PortPreference)i;
                            System.Action click=delegate {state.Preference=pref;auto();};
                            string label=i==0?originalTitle+"（原有策略）":AutomaticTitle(pref);
                            string desc=i==0?originalDetails:
                                (i==1?"首选自制无限储库":"首选 StorageNetwork 自带气液服务器")+"；不可用时自动回退至其他服务器。";
                            newOptions[i]=optionConstructor.Invoke(new object[]{label,desc,selected && state.Preference==pref,click});
                        }
                        options[0]=newOptions[0];options.Insert(1,newOptions[1]);options.Insert(2,newOptions[2]);
                    }
                }
                catch(Exception e){Warn(e);}
            }
            showPicker.Invoke(panel,new object[]{title,options,flag,a,b});
        }
        private static string Mass(double kg)
        {
            return kg>=1000?(kg/1000).ToString("0.##")+"吨":kg.ToString("0.##")+"千克";
        }
        private static bool StorageDetails(Storage __0,ref string __result)
        {
            VirtualReserveState v=VirtualReserveState.Get(__0);
            if(v==null) return true;
            double capacity=ReserveMath.MaxReserve+__0.Capacity();
            __result=v.LockLabel()+"　当前 "+Mass(v.TotalKg)+" / "+Mass(capacity)+"　剩余 "+Mass(Math.Max(0,capacity-v.TotalKg));
            return false;
        }
    }
}
