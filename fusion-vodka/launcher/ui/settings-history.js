"use strict";
// Snapshot only preferences owned by the desktop settings page. Do not include
// paths, credentials, launcher language, key bindings or setup approval.
const settingsHistory=(()=>{
 const key=()=>preference("history-v1");
 const capacity=50;
 const names=()=>[...Object.values(localOptions),"collapse","device-options-v1","lighting-before-compatibility"];
 const local=()=>Object.fromEntries(names().map(k=>[k,localStorage.getItem(preference(k))]));
 let records=[],busy=false,dirty=true,lastLang,pending=null;
 const cleanName=v=>typeof v==="string"?v.replace(/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/g,"").trim().slice(0,24):"";
 function setLocal(values){
  for(const k of names()){
   const v=values?.[k];
   if(typeof v==="string")localStorage.setItem(preference(k),v);
   else localStorage.removeItem(preference(k));
  }
 }
 function save(list){
  const limited=list.slice(0,capacity);
  localStorage.setItem(key(),JSON.stringify(limited));
  records=limited;dirty=true;
 }
 function sync(){
  const button=$("reset-settings"),list=$("settings-history");
  if(!button)return;
  const locked=!native||working||busy||!loaded||state.busy||checking||!config().exists||!!graphicsWrite;
  for(const id of ["reset-settings","undo-settings","capture-settings","settings-history","settings-name","rename-settings","import-graphics","export-graphics"])$(id).disabled=locked;
  $("apply-graphics").disabled=locked||!pending;
  for(const id of ["tune-light","tune-detail"])$(id).disabled=locked||$("upscaler").value==="off";
  if(!dirty&&lastLang===language)return;
  dirty=false;lastLang=language;
  button.textContent=localText("一键恢复默认","Restore defaults");
  button.title=localText("自动备份后重置画面、设备、机型和启动选项。保留启动器语言、游戏目录、存档、按键和缓存。","Back up and reset graphics, devices, console and launch options. Keep launcher language, folders, saves, bindings and caches.");
  $("profiles-title").textContent=localText("我的配置","My profiles");
  $("settings-name").placeholder=localText("快照名称（可选）","Snapshot name (optional)");
  $("settings-name").setAttribute("aria-label",$("settings-name").placeholder);
  $("capture-settings").textContent=localText("保存快照","Save snapshot");
  $("capture-settings").title=localText("保留最近 "+capacity+" 份快照，重置及导入前自动备份。","Keeps the latest "+capacity+" snapshots, including automatic backups before reset and import.");
  $("rename-settings").textContent=localText("重命名","Rename");
  $("rename-settings").title=localText("将输入的名称用于选中快照","Use the name on the left for the selected snapshot");
  $("import-graphics").textContent=localText("导入画面","Import graphics");
  $("export-graphics").textContent=localText("导出画面","Export graphics");
  $("export-graphics").title=localText("分享当前画面和机型，不包含路径、存档或修改器","Share current graphics and console only. Excludes paths, saves and trainer.");
  $("tune-light").textContent=localText("流畅优先","Smooth");
  $("tune-light").title=localText("渲染质量设为性能，纹理至少降低一级。保留帧生成设置。","Performance rendering and at least one texture level down. Keeps frame generation.");
  $("tune-detail").textContent=localText("画质优先","Quality");
  $("tune-detail").title=localText("渲染质量设为质量，恢复原始纹理。保留帧生成设置。","Quality rendering and full textures. Keeps frame generation.");
  $("share-title").textContent=localText("预览画面设置","Preview graphics changes");
  $("share-note").textContent=localText("仅应用下列画面和机型改动。可从最新快照撤销。","Only these graphics and console changes will apply. Restore the latest snapshot to undo.");
  $("share-cancel").textContent=localText("取消","Cancel");
  $("apply-graphics").textContent=localText("应用设置","Apply changes");
  $("undo-settings").textContent=localText("恢复快照","Restore snapshot");
  list.setAttribute("aria-label",localText("设置历史","Settings history"));
  list.hidden=$("rename-settings").hidden=$("undo-settings").hidden=!records.length;
  const selected=list.value;
  list.replaceChildren(...records.map(r=>{
   const stamp=new Date(r.time).toLocaleString(english()?"en-GB":"zh-CN",{month:"2-digit",day:"2-digit",hour:"2-digit",minute:"2-digit",second:"2-digit",hour12:false});
   return new Option((cleanName(r.name)||(r.manual?localText("手动","Saved"):localText("自动","Auto")))+" · "+stamp,String(r.time));
  }));
  if(records.some(r=>String(r.time)===selected))list.value=selected;
 }
 function preview(profile,current){
  const {graphics:g,model}=profile,diff=$("share-diff"),warning=$("share-warning");
  diff.replaceChildren();
  function row(label,a,b){
   if(a===b)return;
   const line=node("div");
   line.append(node("span","",label),node("span","",a+" → "+b));
   diff.append(line);
  }
  const consoleName=v=>v==="series-x"?"Series X":"Series S";
  row(localText("机型","Console"),consoleName(current.model),consoleName(model));
  for(const [id,{key}] of Object.entries(fields)){
   const text=v=>v?displayOption(id,v):localText("默认","Default");
   row(settingName(id),text(current.graphics[key]),text(g[key]));
  }
  const sr=g["display.upscaler"],gen=g["frame.generator"],rate=g["frame.generation"],res=g["display.resolution"];
  const effective=activeGenerator(gen,rate);
  const incompatible=Array.from($("upscaler").options).some(o=>o.value===sr&&o.disabled)||
   (g["display.mode"]==="native"&&sr!=="off"&&model==="series-s"&&!(sr==="dlss"&&seriesSNative.has(res)))||
   (gen!=="default"&&!maxGeneration(gen))||(gen==="goosefg"&&rate==="default")||
   (/^[2-6]x$/.test(rate)&&(sr==="off"||Number(rate[0])>maxGeneration(effective)))||
   (rate!=="off"&&$("dlss-addon").value!=="stock"&&(effective==="dlss"||effective==="default"));
  warning.textContent=incompatible?localText("此配置与当前显卡、扩展或组件不兼容。","This profile is incompatible with the current GPU, extensions or components."):
    !diff.childElementCount?localText("已与当前设置一致。","Already matches your settings."):"";
  warning.hidden=!warning.textContent;
  pending=warning.hidden?{graphics:g,model,revision:current.revision,title:current.title,advancedRevision:current.advancedRevision,priorModel:current.model}:null;
  openSheet("graphics-preview");
 }
 async function apply(mode){
  if(busy||working||state.busy||!native||checking)return;
  const shared=mode==="shared"?pending:null;
  if(mode==="shared"&&!shared)return;
  if(shared)$("graphics-preview").close();
  let target=mode==="restore"?records.find(r=>String(r.time)===$("settings-history").value):null;
  if(mode==="restore"&&!target)return;
  busy=true;sync();
  let captured=false,previous=null;
  try{
   if(graphicsWrite&&!(await graphicsWrite))return;
   if(advancedWritePending()&&!(await flushAdvanced()))return;
   if(working||state.busy)return;
   captured=true;working=true;++lastRefresh;home();
   const current=await call("settingsSnapshot");
   if(current.revision!==formRevision||target&&target.title!==current.title)
    throw Error(localText("配置已变化或快照属于其他游戏，请刷新。","Settings changed or snapshot belongs to another title. Refresh first."));
   if(mode==="export"){
    if(await call("exportGraphicsShare"))notify(localText("已导出画面和机型","Graphics and console exported"));
    return;
   }
   if(mode==="import"){
    const profile=await call("readGraphicsShare");
    if(profile)preview(profile,current);
    return;
   }
   if(shared){
    if(shared.revision!==current.revision||shared.title!==current.title||shared.advancedRevision!==current.advancedRevision||shared.priorModel!==current.model)
     throw Error("STALE");
    target={...current,graphics:shared.graphics,model:shared.model};
   }
   const before={...current,time:Math.max(Date.now(),(records[0]?.time||0)+1),local:local(),manual:mode==="capture"};
   if(before.manual)before.name=cleanName($("settings-name").value);
   save([before,...records]);
   $("settings-history").value=String(before.time);
   if(mode==="capture"){
    $("settings-name").value="";
    notify(localText("已保存设置快照","Settings snapshot saved"));return;
   }
   if(!shared){previous=before.local;setLocal(target?.local);}
   const args={revision:current.revision,advancedRevision:current.advancedRevision,title:current.title};
   if(target)Object.assign(args,{graphics:target.graphics,advanced:target.advanced,model:target.model,trainerState:target.trainer?"on":"off"});
   state=await call(target?"restoreSnapshot":"restoreDefaults",args);
   previous=null;
   $("console-model").value=state.consoleModel;
   $("trainer-enabled").checked=state.trainerEnabled===true;
   if(!shared)$("trainer-keys").value="keep";
   $("collapse").checked=localStorage.getItem(preference("collapse"))!=="off";
   clearAudit();fillForm();deviceOptionsUI.reload();resetSearch();
   await advancedEditor.load(true);
   notify(shared?localText("已导入画面，可恢复最新快照撤销","Graphics imported. Restore the latest snapshot to undo."):target?localText("已恢复快照","Snapshot restored"):
    localText("已恢复默认，可从设置历史撤销","Defaults restored. Use the latest snapshot to undo."));
  }catch(e){
   if(previous)try{setLocal(previous);}catch{}
   notify(mode==="import"?localText("无法读取此文件，请选择有效的 .bgpreset 画面配置。","Cannot read this file. Choose a valid .bgpreset graphics profile."):
    mode==="export"?localText("导出失败，请检查设置和保存位置。","Export failed. Check settings and destination."):
    e.message==="STALE"?localText("设置已更改，请刷新后重试。","Settings changed. Refresh and try again."):e.message);
  }finally{
   busy=false;
   if(captured){working=false;home();}
   sync();
  }
 }
 function connect(){
  try{
   const list=JSON.parse(localStorage.getItem(key())||"[]");
   if(Array.isArray(list))records=list.filter(r=>r&&Number.isFinite(r.time)&&r.graphics&&r.advanced&&r.local).slice(0,capacity);
  }catch{}
  $("reset-settings").onclick=()=>apply("reset");
  $("capture-settings").onclick=()=>apply("capture");
  $("undo-settings").onclick=()=>apply("restore");
  $("rename-settings").onclick=()=>{
   const name=cleanName($("settings-name").value),selected=$("settings-history").value;
   if(!name){$("settings-name").focus();notify(localText("请先输入名称","Enter a snapshot name first"));return;}
   try{save(records.map(r=>String(r.time)===selected?{...r,name}:r));$("settings-name").value="";sync();}
   catch{notify(localText("无法保存名称","Could not save the name"));}
  };
  $("import-graphics").onclick=()=>apply("import");
  $("export-graphics").onclick=()=>apply("export");
  $("apply-graphics").onclick=()=>apply("shared");
  $("graphics-preview").addEventListener("close",()=>{if(!$("graphics-preview").open)pending=null;});
  for(const id of ["tune-light","tune-detail"])$(id).onclick=()=>{
   const detail=id==="tune-detail";
   $("quality").value=detail?"quality":"performance";
   if(detail||$("texture").value==="full")$("texture").value=detail?"full":"1 level down";
   return persistGraphics();
  };
 }
 return {connect,sync};
})();
