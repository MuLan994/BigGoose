"use strict";
// All networking and verification belong to the launcher. The page only
// requests operations and never sends it URLs, file names or version data.
const launcherUpdates=(()=>{
 let stage="idle",release={},progress=0,automaticAttempted=false,savingRoute=false;
 const enabled=()=>$("update-auto").checked;
 const pendingDownload=()=>stage==="downloading"||stage==="cancelling";
 const installBlocked=()=>state.busy||working||copying||scanBusy||checking||heapPending||needsSetup;
 const canDownload=()=>["available","failed","cancelled"].includes(stage)&&release.status==="available";
 const staged=()=>["ready","busy","installing"].includes(stage);
 const L=(zh,en)=>localText(zh,en);
 function syncTrigger(){
  const trigger=$("launcher-updates");
  trigger.disabled=working||copying||heapPending||!loaded||needsSetup;
  const update=canDownload()||stage==="manual";
  trigger.classList.toggle("has-update",update||staged()||pendingDownload());
  const label=pendingDownload()?L("下载中 ","Download ")+progress+"%":
   staged()?L("安装更新","Install update"):update?L("有新版本","Update ready"):L("检查更新","Updates");
  const span=trigger.querySelector("span");
  if(span.textContent!==label)span.textContent=label;
 }
 function sync(){
  syncTrigger();
  const sheet=$("update-sheet");
  if(!sheet.open)return;
  const blocked=installBlocked()||stage==="busy";
  const messages={
   idle:L("检查 Biggoose 更新","Check for updates"),
   checking:L("正在检查更新…","Checking for updates…"),
   current:L("已经是最新版本","You’re up to date"),
   offline:L("暂时无法检查更新","Couldn’t check for updates"),
   available:L("发现新版本","An update is available"),
   manual:L("新版本需要手动更新","Manual update available"),
   downloading:L("正在下载并校验","Downloading and verifying"),
   cancelling:L("正在取消下载…","Cancelling download…"),
   cancelled:L("下载已取消","Download cancelled"),
   failed:L("未能完成下载或校验","Download or verification failed"),
   ready:L("更新包已就绪","Ready to install"),
   busy:L("稍后可安装","Waiting to install"),
   installing:L("正在准备重启…","Preparing to restart…")
  };
  const current=release.current?L("当前版本 ","Installed ")+release.current:"Biggoose";
  const next=release.version&&stage!=="current"?" → "+release.version:"";
  const size=next&&release.size>0?" · "+(release.size/1048576).toFixed(1)+" MiB":"";
  sheet.dataset.stage=stage;
  $("update-title").textContent=L("启动器更新","Launcher updates");
  $("update-status").textContent=messages[stage];
  $("update-version").textContent=current+next+size;
  $("update-progress").hidden=!pendingDownload();
  $("update-progress").value=progress;
  $("update-hint").textContent=stage==="offline"?L("可切换下载线路后重新检查，或导入带签名清单的离线更新包。","Change the download source and check again, or import a signed offline update bundle."):
   stage==="current"?L("离线更新需要带签名清单的新版离线 ZIP。","Offline updates require a newer ZIP bundle with its signed manifest."):
   stage==="failed"&&!canDownload()?L("需要包含签名清单且版本更新的离线包。当前安装未改动。","Choose a newer offline bundle with a signed manifest. No changes made."):
   stage==="manual"?L("请在 GitHub 发布页下载完整安装包。","Download the full package from GitHub Releases."):
   stage==="failed"?L("当前安装未改动。可续传或导入发布页的原版 ZIP，版本与校验值必须一致。","No changes made. Resume or import the original ZIP matching the signed release."):
   stage==="cancelled"?L("再次下载将复用已完成的分段。","Completed blocks are kept for your next attempt."):
   staged()&&stage!=="installing"?(blocked?L("请退出游戏，待其他任务完成后再试。","Exit the game and let other tasks finish first."):
    L("安装会关闭并重新打开启动器。","The launcher will close and reopen to install the update.")):
   pendingDownload()?L("关闭窗口后在后台继续。中断后重试可续传。","Continues in the background. Retry to resume interrupted downloads."):
   stage==="available"?L("支持断点续传，也可导入对应版本的原版 ZIP。安装前会核对签名和文件。","Resume downloads or import the matching release ZIP. The signed manifest and files are checked before installation."):"";
  $("update-caption").textContent=stage==="current"?L("本版更新内容","What’s new in this version"):L("更新内容","What’s new");
  // Pick at render time so a language change during a request also takes
  // effect. A legacy release body or a missing translation stays hidden.
  const source=release.notes;
  const localized=source&&typeof source==="object"?source[L("zh","en")]:null;
  const notes=typeof localized==="string"&&stage!=="offline"?localized.trim():"";
  $("update-changes").hidden=!notes;
  const text=$("update-notes");
  if(text.textContent!==notes){
   text.textContent=notes;
   text.scrollTop=0;
  }
  const route=$("update-route"),preferred=state.chinaFirst?"Gitee":"GitHub";
  $("update-route-label").textContent=L("下载线路","Download source");
  route.options[0].textContent=L("自动 · Windows 地区","Auto · Windows region");
  route.options[1].textContent=L("Gitee 优先","Gitee first");
  route.options[2].textContent=L("GitHub 优先","GitHub first");
  if(!savingRoute)route.value=state.downloadRoute||"auto";
  route.disabled=savingRoute||pendingDownload()||stage==="checking"||stage==="installing";
  $("update-route-hint").textContent=L("更新和模组包优先使用 "+preferred+"，失败后自动切换。",
   "Updates and mod packs try "+preferred+" first and switch automatically on failure.");
  $("update-auto-label").textContent=L("每天自动检查更新","Check daily for updates");
  $("update-release").textContent=L("GitHub 发布页 ↗","GitHub Releases ↗");
  $("update-check").textContent=stage==="checking"?L("检查中…","Checking…"):L("重新检查","Check again");
  $("update-check").hidden=pendingDownload()||staged();
  $("update-check").disabled=stage==="checking"||savingRoute;
  $("update-download").hidden=!canDownload();
  $("update-download").disabled=savingRoute;
  $("update-import").hidden=stage==="checking"||pendingDownload()||staged();
  $("update-import").textContent=canDownload()?L("导入 ZIP","Import ZIP"):L("离线更新","Offline update");
  $("update-download").textContent=stage==="failed"||stage==="cancelled"?L("继续下载","Resume"):L("下载更新","Download");
  $("update-cancel").hidden=!pendingDownload();
  $("update-cancel").disabled=stage==="cancelling";
  $("update-cancel").textContent=L("取消下载","Cancel download");
  $("update-install").hidden=!staged();
  $("update-install").disabled=installBlocked()||stage==="installing";
  $("update-install").textContent=L("安装并重启","Install and restart");
 }
 async function check(manual){
  if(stage==="checking"||pendingDownload()||staged())return;
  stage="checking";release={};sync();
  try{
   const r=await call("updateCheck",{manual});
   if(r?.status==="skipped"&&!manual){
    stage="idle";
    if($("update-sheet").open)return check(true);
    return;
   }
   if(!["available","manual","current","offline"].includes(r?.status))throw Error();
   stage=r.status;release=r;
  }catch{stage="offline";}
  finally{sync();}
 }
 function automatic(){
  if(!native||!loaded||needsSetup||automaticAttempted||!enabled())return;
  automaticAttempted=true;
  return check(false);
 }
 function open(){
  if($("launcher-updates").disabled||document.querySelector("dialog[open]"))return;
  if(!native){notify(L("请用 Biggoose.exe 打开","Open Biggoose.exe"));return;}
  openSheet("update-sheet");
  sync();
  if(["idle","current","offline"].includes(stage))return check(true);
 }
 async function download(local=false){
  if((!local&&!canDownload())||stage==="checking"||pendingDownload()||staged()||!$("update-sheet").open)return;
  const before=stage;
  progress=0;stage="downloading";sync();
  try{
   const r=await call("updateDownload",{mode:local?"local":"online"});
   if(r?.status==="dismissed"){stage=before;sync();return;}
   if(local&&r?.status==="ready"&&r.version)release={current:release.current,version:r.version,size:r.size};
   stage=r?.status==="ready"?"ready":r?.status==="cancelled"?"cancelled":"failed";
  }catch{stage="failed";}
  sync();
 }
 async function install(){
  if(!staged()||stage==="installing"||installBlocked()||!$("update-sheet").open)return;
  stage="installing";sync();
  try{
   if(advancedWritePending()&&!(await flushAdvanced())||graphicsWrite&&!(await graphicsWrite)||
      keyWritePending()&&!(await saveKeys())||installBlocked()||!$("update-sheet").open){
    stage="ready";return;
   }
   const r=await call("updateInstall");
   if(r?.status==="busy")stage="busy";
   else if(r?.status!=="installing")throw Error();
  }catch{
   stage="ready";
   notify(L("未能开始安装，请稍后重试。","Couldn’t start installation. Please try again."));
  }finally{sync();}
 }
 function connect(){
  const preferenceKey=preference("daily-updates"),toggle=$("update-auto");
  $("update-route").onchange=async e=>{
   if(e.target.disabled)return;
   savingRoute=true;sync();
   try{
    const result=await call("updateRoute",{route:e.target.value});
    state.downloadRoute=result.downloadRoute;
    state.chinaFirst=result.chinaFirst;
   }catch{notify(L("无法保存下载线路，请检查目录权限。","Could not save the download source. Check folder permissions."));}
   finally{savingRoute=false;sync();}
  };
  toggle.checked=true;
  try{toggle.checked=localStorage.getItem(preferenceKey)!=="off";}catch{}
  toggle.onchange=()=>{
   try{localStorage.setItem(preferenceKey,toggle.checked?"on":"off");}
   catch{notify(L("当前窗口无法记住本机设置。","This preference could not be saved."));}
  };
  $("launcher-updates").onclick=open;
  $("update-release").onclick=()=>openDesktop("updateRelease",$("update-release"));
  $("update-check").onclick=()=>check(true);
  $("update-download").onclick=()=>download();
  $("update-import").onclick=()=>download(true);
  $("update-install").onclick=install;
  $("update-cancel").onclick=async()=>{
   if(stage!=="downloading")return;
   stage="cancelling";sync();
   try{await call("updateCancel");}
   catch{if(stage==="cancelling"){stage="downloading";sync();}}
  };
  native?.addEventListener("message",e=>{
   if(e.data?.event!=="updateProgress"||!pendingDownload()||!Number.isFinite(e.data.percent))return;
   const value=Math.max(0,Math.min(100,Math.floor(e.data.percent)));
   if(value!==progress){
    progress=value;
    syncTrigger();
    $("update-progress").value=progress;
   }
  });
 }
 return {connect,sync,automatic,open};
})();
