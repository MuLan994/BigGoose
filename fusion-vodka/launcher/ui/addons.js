"use strict";
const addons=(()=>{
 const L=(zh,en)=>localText(zh,en);
 let model={route:"",status:"checking"},sequence=0,job="",preview=null,committing=false;
 const route=()=>model.route;
 const on=()=>advancedEditor.setting("neural_rendering")==="on";
 const ready=()=>model.status==="ready"&&state.components?.[route()]?.ready;
 const errors={
  BUSY:["请退出游戏并等待当前任务完成。","Exit the game and wait for the current task to finish."],
  STALE:["预览已过期，请重新选择文件。","Preview expired. Select the file again."],
  FORMAT:["请选择包含 x64 ASI 或 DLL 的 ZIP，或直接选择插件文件。","Select an x64 ASI, DLL or a ZIP containing those plugins."],
  UNSAFE:["压缩包内含不安全的路径或链接，已停止导入。","The archive contains an unsafe path or link."],
  LINK:["请选择实际文件和目录，不支持链接。","Choose a regular file and folder, not a link."],
  X64:["插件不是有效的 Windows x64 DLL 或 ASI。","This plugin is not a valid Windows x64 DLL or ASI."],
  GPU:["当前显卡没有匹配的 DLSS 5 模型。","No matching DLSS 5 model for this GPU."],
  PROXY:["包内有代理加载器或保留组件，请单独选择兼容的插件。","This package includes a proxy or a reserved library. Choose the plugin separately."],
  DUP:["压缩包内有同名文件，请解压后单独选择。","Duplicate names found. Extract and choose a single file."],
  SIZE:["文件大小或数量超出限制。","File size or count exceeds the import limit."],
  NO_MODS:["LARP_NO_MODS 已禁用外部模组，可先停用安装。","LARP_NO_MODS blocks plugins. Install disabled instead."],
  CONFLICT:["已有同名文件，未覆盖。请在模组目录检查已启用和已停用的插件。","An existing file was preserved. Check both enabled and disabled plugins in the mods folder."],
  MODEL:["模型与显卡或版本不匹配，请导入 NR v0.10.11 完整 ZIP 或对应的 nvngx_dlssnr.dll。","Model mismatch. Import the standalone NR v0.10.11 ZIP or the matching nvngx_dlssnr.dll."],
  HASH:["文件校验失败，未安装。请重新下载。","Checksum mismatch. Nothing installed. Download the file again."],
  NETWORK:["连接失败，请重试或从发布页下载后导入。","Connection failed. Retry or import an archive from the release page."],
  RANGE:["网络不支持分段下载。请从发布页获取 standalone ZIP 后导入。","Range requests unavailable. Download the standalone ZIP from Releases and import it."],
  ACCESS:["无法写入，请检查目录权限或文件占用。","Check folder permissions and close programs using these files."]
 };
 function problem(e,isModel=false){
  const key=isModel&&e.message==="FORMAT"?"MODEL":e.message;
  return errors[key]?L(...errors[key]):L("操作未完成，请检查文件、可用空间和网络。","Operation incomplete. Check the file, disk space and network.");
 }
 function restriction(){
  if($("upscaler").value==="off")return L("请先开启超分。","Enable upscaling first.");
  const rate=$("generation").value;
  if(route()==="openNR"&&$("dlss-addon").value==="mfg"&&/^[2-4]x$/.test(rate)&&activeGenerator($("generator").value,rate)==="dlss")
   return L("请先关闭 MFG 扩展或切换帧生成器。","Disable the MFG extension or change frame generator first.");
  return "";
 }
 function reason(){
  if(model.status==="checking")return L("正在校验模型…","Checking model…");
  if(!route())return L(...errors.GPU);
  if(!ready())return L("请在上方 DLSS 5 区域下载或导入模型。","Download or import a model in the DLSS 5 section above.");
  return restriction();
 }
 function render(){
  const text=(id,t)=>{if($(id).textContent!==t)$(id).textContent=t;};
  const supported=!!route(),verified=ready(),locked=!native||state.busy||working||!!job||committing;
  const pending=model.status==="checking",legacy=route()==="openNR";
  text("nr-label",L("神经渲染","Neural Rendering"));
  const label=pending?L("正在校验","Checking"):!supported?L("不支持","Unavailable"):
   verified?(on()&&!restriction()?L("已开启 · 下次启动","On · next launch"):L("已校验","Verified")):
   model.status==="invalid"?L("模型不匹配","Model mismatch"):model.status==="blocked"?L("无法读取","Unreadable"):
   model.status==="missing"?L("缺少模型","Not installed"):L("请重新检测","Recheck");
  text("nr-badge",label);
  $("nr-badge").classList.toggle("verified",!!verified);
  const detail=legacy?L("openNR · 第三方实验模型，未签名 · 183 MiB","openNR · experimental unsigned third-party model · 183 MiB"):
   L("NVIDIA 签名模型 · 174 MiB","NVIDIA-signed model · 174 MiB");
  text("nr-info",pending?L("正在匹配显卡与本地文件…","Checking your GPU and files…"):!supported?L(...errors.GPU):
   detail+L("。需要 Windows 和 610.88 或更新的驱动。",". Requires Windows and driver 610.88 or newer. ")+
   (state.busy?L("请退出游戏后再修改。","Exit the game to make changes."):restriction()||(!verified?L("支持断点续传。","Resumable download."):"")));
  text("nr-install",restriction()?L("下载模型","Download model"):L("下载并开启","Download & enable"));
  text("nr-toggle",on()?L("关闭","Turn off"):L("开启","Turn on"));
  text("nr-refresh",L("重新检测","Recheck"));
  text("nr-import",L("导入 ZIP / DLL","Import ZIP / DLL"));
  $("nr-install").hidden=!!verified||!supported;
  $("nr-install").title=L("按显卡选择模型。下载完成后校验 SHA-256。","Checks the SHA-256 of the model selected for your GPU.");
  $("nr-import").hidden=!supported;
  $("nr-toggle").hidden=!verified&&!on();
  $("nr-toggle").disabled=locked||pending||!on()&&!!reason();
  $("nr-refresh").disabled=!native||pending||!!job;
  for(const k of ["nr-import","nr-install"])$(k).disabled=locked||pending||!supported;
  text("mod-title",L("导入本地模组","Import local mods"));
  text("mod-shortcut",L("下载或导入外部模组 ↓","Download or import mods ↓"));
  text("mod-guide",state.busy?L("退出游戏后可安装或切换模组。","Exit the game to install or switch mods."):
   L("ZIP 无需解压，也可单独选 x64 ASI 或 DLL。安装前可选择插件。","Choose a ZIP directly or a single x64 ASI or DLL. Review plugins before installing."));
  text("mod-import",L("选择文件","Choose file"));
  text("vice-guide",L("插件框架与可选菜单。安装时可取消勾选菜单。","Plugin framework with an optional menu. Deselect the menu if unneeded."));
  text("radio-guide",L("需要 Spotify 桌面端。此插件有自己的更新功能。","Requires Spotify desktop. This plugin has its own updater."));
  for(const key of ["nr","vice","radio"])text(key+"-page",L("发布页 ↗","Releases ↗"));
  for(const key of ["vice","radio"])text(key+"-install",L("下载并预览","Download & review"));
  for(const key of ["mod-import","vice-install","radio-install"])$(key).disabled=locked;
 }
 function setModel(value){
  model=value;
  if(route()&&state.components)state.components[route()]={...state.components[route()],ready:value.status==="ready"};
  advancedEditor.availability();syncControls();render();
 }
 async function inspect(){
  if(job)return;
  const token=++sequence;
  model={route:"",status:"checking"};render();
  try{
   const next=native?await call("nrStatus"):null;
   if(token!==sequence)return;
   setModel(next?.status?next:{route:"",status:"unsupported"});
  }catch{if(token===sequence)setModel({route:"",status:"blocked"});}
 }
 async function toggle(enable){
  if(enable&&reason()){notify(reason());return;}
  if(!await advancedEditor.setNR(enable))notify(L("设置未保存，请重新读取高级画面设置。","Setting not saved. Reload advanced graphics."));
  else notify(enable?L("已开启 DLSS 5，下次启动时生效。","DLSS 5 enabled for the next launch."):L("已关闭 DLSS 5。","DLSS 5 disabled."));
  render();
 }

 const chosen=()=>Array.from($("addon-files").querySelectorAll("input:checked"),c=>c.value);
 function selection(){
  const empty=chosen().length===0;
  $("addon-enable").disabled=$("addon-park").disabled=committing||empty;
 }
 function review(plan){
  preview=plan;
  $("addon-title").textContent=L("选择要安装的插件","Select plugins");
  $("addon-detail").textContent=L("仅导入勾选的插件及其同名配置。已存在的文件会保留。","Imports selected plugins and matching settings only. Existing files are preserved.");
  $("addon-progress").hidden=true;
  const files=$("addon-files");
  for(const file of plan.plugins){
   const item=node("label"),box=node("input");
   box.type="checkbox";box.checked=true;box.value=file;box.onchange=selection;
   item.append(box,node("span","",file));files.append(item);
  }
  if(plan.settings?.length)files.append(node("small","",L("关联配置 · ","Settings · ")+plan.settings.join(", ")));
  $("addon-risk").textContent=L("启用后，插件会在下次启动时执行本机代码。请确认来源可信。","Enabled plugins run native code on next launch. Only enable plugins you trust.");
  $("addon-risk").hidden=$("addon-enable").hidden=$("addon-park").hidden=false;
  $("addon-enable").textContent=L("安装并启用","Install & enable");
  $("addon-park").textContent=L("安装但停用","Install disabled");
  selection();
 }
 async function install(mode){
  if(!preview||committing||!chosen().length)return;
  committing=true;selection();$("addon-close").disabled=true;
  try{
   const data=await call("installMods",{id:preview.id,selection:JSON.stringify(chosen()),mode});
   preview=null;$("addon-dialog").close();
   const result=$("mod-result");
   result.hidden=false;
   result.textContent=data.count+L(" 个插件已安装"," plugin(s) installed")+
    (data.enabled?L("，下次启动时加载。"," · enabled for next launch."):L("，当前停用。"," · currently disabled."));
   await showMods();
  }catch(e){notify(problem(e));}
  finally{committing=false;$("addon-close").disabled=false;selection();render();}
 }
 async function cancel(){
  if(committing||$("addon-close").disabled)return;
  $("addon-close").disabled=true;
  try{
   if(job||preview)await call("cancelAddon");
   if(!job){preview=null;$("addon-dialog").close();}
  }catch(e){notify(problem(e));}
  finally{$("addon-close").disabled=false;}
 }
 function progress(percent){
  const p=$("addon-progress");
  if(!Number.isFinite(percent))return;
  p.value=Math.max(0,Math.min(100,percent));
  $("addon-detail").textContent=percent>=99?L("正在校验文件…","Verifying files…"):
   L("正在下载","Downloading")+" · "+p.value+"%"+(job==="nr"?L(" · 中断后可续传"," · resumable"):"");
 }
 async function prepare(provider){
  if(job||preview||committing)return;
  const modelRequest=provider==="nr"||provider==="modelFile";
  if(modelRequest)++sequence;
  job=provider;render();
  $("mod-result").hidden=true;
  $("addon-title").textContent=modelRequest?"DLSS 5":L("准备模组","Preparing mods");
  $("addon-detail").textContent=provider.endsWith("File")?L("选择文件后将自动检查…","Choose a file to verify…"):L("正在连接下载源…","Connecting…");
  $("addon-close").textContent=L("取消","Cancel");
  $("addon-files").replaceChildren();$("addon-progress").removeAttribute("value");
  $("addon-progress").hidden=false;
  $("addon-risk").hidden=$("addon-enable").hidden=$("addon-park").hidden=true;
  const d=$("addon-dialog");
  openSheet(d.id);
  try{
   const result=await call("prepareAddon",{provider});
   if(result.cancelled){d.close();return;}
   if(!modelRequest){review(result);return;}
   d.close();
   if(!result.installed)throw Error("MODEL");
   setModel({route:result.route,status:"ready"});
   if(restriction())notify(L("模型已安装。","Model installed. ")+restriction());
   else await toggle(true);
  }catch(e){d.close();notify(problem(e,modelRequest));}
  finally{job="";render();}
 }
 function connect(){
  for(const [id,provider] of Object.entries({"nr-import":"modelFile","nr-install":"nr","mod-import":"modFile","vice-install":"vice","radio-install":"radio"}))
   $(id).onclick=()=>prepare(provider);
  for(const k of ["nr","vice","radio"]){
   const b=$(k+"-page");b.onclick=()=>openDesktop("link",b,k+"Source");
  }
  $("nr-refresh").onclick=inspect;
  $("nr-toggle").onclick=()=>toggle(!on());
  $("addon-enable").onclick=()=>install("enable");$("addon-park").onclick=()=>install("park");
  $("addon-close").onclick=cancel;
  $("addon-dialog").addEventListener("cancel",e=>{e.preventDefault();cancel();});
  native?.addEventListener("message",e=>{
   const m=e.data;
   if(job&&!preview&&m?.event==="addonProgress"&&pending.has(m.job))progress(m.percent);
  });
  render();
 }
 connect();
 return {render,inspect,route,reason};
})();
