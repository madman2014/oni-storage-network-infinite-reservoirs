using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ReservoirIntegration
{
    internal static class WholeTransferUI
    {
        private static MethodInfo showTransfer,findItems,networkTargets,online,connected,reachable,worldId;
        private static MethodInfo closeModal,createFrame,addText,addRow,addButton,chooseTarget,showMessage,refresh,toast;
        private static FieldInfo modalRoot;
        [ThreadStatic] private static bool nativeDialog;
        private static MethodInfo Require(Type t,string n,params Type[] args)
        {
            MethodInfo m=AccessTools.Method(t,n,args);
            if(m==null)throw new MissingMethodException(t.FullName,n);
            return m;
        }
        internal static void Install(Assembly a,Harmony h)
        {
            Type panel=a.GetType("StorageNetwork.UI.StorageNetworkPanel",true);
            Type rules=a.GetType("StorageNetwork.Core.StorageNetworkStorageRules",true);
            Type selector=a.GetType("StorageNetwork.Services.StorageTargetSelector",true);
            Type worlds=a.GetType("StorageNetwork.Core.StorageNetworkWorldUtility",true);
            showTransfer=Require(panel,"ShowTransferDialog",typeof(Storage),typeof(string));
            findItems=Require(panel,"FindStoredItems",typeof(Storage),typeof(string));
            networkTargets=Require(rules,"GetNetworkStorageTargets",typeof(Storage));
            online=Require(rules,"IsModStorageOnline",typeof(Storage));
            connected=Require(rules,"IsConnectedNetworkStorage",typeof(Storage));
            reachable=Require(selector,"IsStorageReachableFromWorld",typeof(Storage),typeof(int));
            worldId=Require(worlds,"GetObjectWorldId",typeof(GameObject));
            closeModal=Require(panel,"CloseModal");
            createFrame=Require(panel,"CreateModalFrame",typeof(string),typeof(float),typeof(float),typeof(GameObject).MakeByRefType());
            addText=AccessTools.Method(panel,"AddModalText");
            addRow=Require(panel,"AddHorizontalRow",typeof(Transform),typeof(float));
            addButton=Require(panel,"AddModalButton",typeof(Transform),typeof(string),typeof(float),typeof(System.Action));
            chooseTarget=Require(panel,"ShowTargetSelectionDialog",typeof(Storage),typeof(List<Storage>),typeof(Storage),typeof(System.Action<Storage>));
            showMessage=Require(panel,"ShowMessageDialog",typeof(string),typeof(string));
            refresh=AccessTools.Method(panel,"RefreshStoragePanel");
            toast=Require(panel,"ShowOperationToast",typeof(string));
            modalRoot=AccessTools.Field(panel,"modalRoot");
            if(addText==null||refresh==null||modalRoot==null)throw new MissingMemberException("whole transfer modal API");
            h.Patch(showTransfer,prefix:new HarmonyMethod(typeof(WholeTransferUI),"ChooseMode"));
            Debug.Log("[ReservoirIntegration] v0.2.4 whole reserve transfer UI installed");
        }

        private static string Mass(double kg){return kg.ToString("0.########")+" kg";}
        private static string TankName(Storage s)
        {
            VirtualReserveState v=VirtualReserveState.Get(s);
            return KSelectableExtensions.GetProperName(s)+(v==null?"":"（"+v.LockLabel()+"，"+Mass(v.TotalKg)+"）");
        }
        private static bool Available(Storage source,Storage destination)
        {
            if(source==null||destination==null||source==destination)return false;
            if(!(bool)online.Invoke(null,new object[]{source})||!(bool)online.Invoke(null,new object[]{destination}))return false;
            if(!(bool)connected.Invoke(null,new object[]{source})||!(bool)connected.Invoke(null,new object[]{destination}))return false;
            int world=(int)worldId.Invoke(null,new object[]{source.gameObject});
            if(!(bool)reachable.Invoke(null,new object[]{destination,world}))return false;
            List<Storage> list=networkTargets.Invoke(null,new object[]{source}) as List<Storage>;
            return list!=null && list.Contains(destination);
        }
        private static List<Storage> Targets(Storage source,SimHashes element)
        {
            List<Storage> result=new List<Storage>();
            VirtualReserveState from=VirtualReserveState.Get(source);
            if((from==null && VirtualReserveState.NativeFluidServerKind(source)==0) || !(bool)online.Invoke(null,new object[]{source}) || !(bool)connected.Invoke(null,new object[]{source}))return result;
            int world=(int)worldId.Invoke(null,new object[]{source.gameObject});
            List<Storage> list=networkTargets.Invoke(null,new object[]{source}) as List<Storage>;
            if(list==null)return result;
            foreach(Storage s in list)
            {
                string why;
                VirtualReserveState to=VirtualReserveState.Get(s);
                if(to!=null && s!=source && (bool)online.Invoke(null,new object[]{s}) &&
                    (bool)reachable.Invoke(null,new object[]{s,world}) && VirtualReserveState.CanMoveAllFrom(source,to,element,out why))
                    result.Add(s);
            }
            return result;
        }
        private static void Modal(object panel,string title,string text,string[] buttons,System.Action[] actions)
        {
            closeModal.Invoke(panel,null);
            object[] args={title,620f,220f,null};
            GameObject root=createFrame.Invoke(panel,args) as GameObject;
            GameObject body=args[3] as GameObject;
            if(root==null||body==null)throw new InvalidOperationException("modal construction failed");
            modalRoot.SetValue(panel,root);
            object font=Enum.ToObject(addText.GetParameters()[3].ParameterType,0);
            addText.Invoke(panel,new object[]{body.transform,text,14,font});
            GameObject row=addRow.Invoke(panel,new object[]{body.transform,6f}) as GameObject;
            if(row==null)throw new InvalidOperationException("modal row construction failed");
            for(int i=0;i<buttons.Length;i++)
                addButton.Invoke(panel,new object[]{row.transform,buttons[i],185f,actions[i]});
        }
        private static void Normal(object panel,Storage s,string key)
        {
            closeModal.Invoke(panel,null);
            nativeDialog=true;
            try{showTransfer.Invoke(panel,new object[]{s,key});}
            finally{nativeDialog=false;}
        }
        private static bool ChooseMode(object __instance,Storage __0,string __1)
        {
            if(nativeDialog || (VirtualReserveState.Get(__0)==null && VirtualReserveState.NativeFluidServerKind(__0)==0))return true;
            try
            {
                List<GameObject> items=findItems.Invoke(null,new object[]{__0,__1}) as List<GameObject>;
                if(items==null||items.Count==0||items[0]==null)return true;
                PrimaryElement pe=items[0].GetComponent<PrimaryElement>();
                if(pe==null)return true;
                SimHashes element=pe.ElementID;
                object panel=__instance;Storage source=__0;string key=__1;
                List<Storage> list=Targets(source,element);
                if(list.Count==0)return true;
                Modal(panel,"选择转移方式",
                    "普通转移沿用物理容量限制。全库存转移将源库所选气液的全部库存直接记入同类无限库虚拟库存，不受目标缓冲区剩余容量限制。",
                    new string[]{"普通转移","全库存转移","取消"},
                    new System.Action[]{delegate{Normal(panel,source,key);},
                        delegate{SelectDestination(panel,source,element);},
                        delegate{closeModal.Invoke(panel,null);}});
                return false;
            }
            catch(Exception ex)
            {
                Debug.LogWarning("[ReservoirIntegration] whole transfer UI fallback: "+ex);
                try{closeModal.Invoke(__instance,null);}catch{}
                return true;
            }
        }
        private static void SelectDestination(object panel,Storage source,SimHashes element)
        {
            try
            {
                List<Storage> list=Targets(source,element);
                if(list.Count==0){showMessage.Invoke(panel,new object[]{"全库存转移","没有可接收全部库存的同类无限库。"});return;}
                System.Action<Storage> selected=delegate(Storage target){if(target==null)closeModal.Invoke(panel,null);else Confirm(panel,source,target,element);};
                chooseTarget.Invoke(panel,new object[]{source,list,null,selected});
            }
            catch(Exception e){Failure(panel,e);}
        }
        private static void Confirm(object panel,Storage source,Storage target,SimHashes element)
        {
            try
            {
                VirtualReserveState from=VirtualReserveState.Get(source),to=VirtualReserveState.Get(target);
                string reason="网络目标已不可用";
                double amount;
                if(to==null||!Available(source,target)||!VirtualReserveState.PreviewMoveAllFrom(source,to,element,out amount,out reason))
                {showMessage.Invoke(panel,new object[]{"全库存转移失败",reason});return;}
                Element e=ElementLoader.FindElementByHash(element);
                string material=e==null?element.ToString():e.name.ToString();
                string details="源库："+TankName(source)+"\n目标："+TankName(target)+"\n"+material+"："+Mass(amount)+"（确认时重新核算全部所选库存；其他物质保留）";
                Modal(panel,"确认全库存转移",details,
                    new string[]{"确认全部转移","重新选择","取消"},
                    new System.Action[]{delegate{Execute(panel,source,target,element);},
                        delegate{SelectDestination(panel,source,element);},
                        delegate{closeModal.Invoke(panel,null);}});
            }
            catch(Exception e){Failure(panel,e);}
        }
        private static void Execute(object panel,Storage source,Storage target,SimHashes element)
        {
            try
            {
                VirtualReserveState from=VirtualReserveState.Get(source),to=VirtualReserveState.Get(target);
                string reason="网络目标已不可用";double mass;
                if(to==null||!Available(source,target)||!VirtualReserveState.MoveAllFrom(source,to,element,out mass,out reason))
                {showMessage.Invoke(panel,new object[]{"全库存转移失败",reason});return;}
                closeModal.Invoke(panel,null);
                refresh.Invoke(panel,new object[]{Enum.ToObject(refresh.GetParameters()[0].ParameterType,2)});
                toast.Invoke(panel,new object[]{"已转移全部库存："+Mass(mass)});
            }
            catch(Exception e){Failure(panel,e);}
        }
        private static void Failure(object panel,Exception e)
        {
            Debug.LogError("[ReservoirIntegration] whole transfer UI: "+e);
            try{showMessage.Invoke(panel,new object[]{"全库存转移","操作异常，请检查源库与目标库库存及日志后再继续。"});}catch{}
        }
    }
}
