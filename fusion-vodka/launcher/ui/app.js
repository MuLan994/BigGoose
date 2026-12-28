"use strict";
const $ = id => document.getElementById(id);
const native = window.chrome && window.chrome.webview;
const pages={home:"启动台",display:"画面与性能",keymap:"按键映射",logs:"运行日志",trainer:"模组",transfer:"数据迁移"};
const preview={exists:true,values:{"display.resolution":"1920x1080","display.upscaler":"dlss","display.mode":"performance","frame.base_fps":"30","frame.generation":"off","frame.generator":"default","frame.reflex":"on","memory.texture_detail":"1 level down","title.object_detail_distance":"1","memory.stream_percent":"40","perf.quad_variant_wait":"off"}};
const localOptions={"dlss-addon":"dlssAddon","trainer-corner":"trainerCorner","input-mode":"pad",workers:"workers","fsr-version":"fsr",prefetch:"prefetch",ghost:"ghost",overlay:"overlay"};
// Preserve locally saved input and rendering preferences from the former default configuration.
const preference=key=>location.pathname+":standard:"+key;
const setupKey=location.pathname+":biggoose2-setup";
const paths = {
 picture:"M3 4h18v16H3z M3 16l5-5 4 4 3-3 6 6 M16 8a1 1 0 1 1-2 0 1 1 0 1 1 2 0",
 pulse:"M2 12h5l3-8 4 16 3-8h5",download:"M12 3v12m-5-5 5 5 5-5 M4 15v5h16v-5",cpu:"M5 5h14v14H5z M9 9h6v6H9z M9 2v3m6-3v3M9 19v3m6-3v3M2 9h3m-3 6h3M19 9h3m-3 6h3",memory:"M2 6h20v11H2z M5 9v4m4-4v4m5-4v4m4-4v4M5 17v2m4-2v2m6-2v2m4-2v2",
 copy:"M9 8h11v13H9z M15 5V3H4v13h2",
 search:"M20 20l-5-5 M17 10.5a6.5 6.5 0 1 1-13 0 6.5 6.5 0 0 1 13 0",
 history:"M3 11a9 9 0 1 1 2 7 M3 5v6h6 M12 7v5l4 2",
 spark:"M10 3l2.2 6.5L19 12l-6.8 2.5L10 21l-2.2-6.5L1 12l6.8-2.5Z M20 2v5m-2.5-2.5h5",
 keyboard:"M2 5h20v14H2z M6 9h.2M10 9h.2M14 9h.2M18 9h.2M6 12h.2M10 12h.2M14 12h.2M18 12h.2M8 15h8",
 close:"M5 5l14 14M19 5L5 19", minimize:"M4 12h16",folder:"M3 6h7l2 2h9v11H3z M3 10h18", globe:"M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M2 12h20M12 2c-6 5-6 15 0 20 6-5 6-15 0-20",
 pad:"M8 6h8q4 0 5 5l1 6q0 4-4 2l-3-3H9l-3 3q-4 2-4-2l1-6q1-5 5-5 M6 11h4 M8 9v4 M15 12h.1 M18 10h.1",
 shield:"M12 2l8 3v6c0 5-4 9-8 11-4-2-8-6-8-11V5z M8 12l3 3 5-6",
 file:"M5 3h9l5 5v13H5z M14 3v6h5",
 home:"M3 10l9-7 9 7v10h-6v-6H9v6H3z",display:"M3 4h18v13H3z M8 21h8 M12 17v4",
 layers:"M2 8l10-5 10 5-10 5z M3 12l9 5 9-5 M3 16l9 5 9-5",
 log:"M5 3h14v18H5z M8 8h8 M8 12h8 M8 16h5",chip:"M6 6h12v12H6z M9 2v4m6-4v4M9 18v4m6-4v4M2 9h4m-4 6h4m12-6h4m-4 6h4",
 play:"M7 4l13 8-13 8z",
 refresh:"M20 7v5h-5 M4 17v-5h5 M19 9a7 7 0 0 0-12-3 M5 15a7 7 0 0 0 12 3"
};
function icon(el,key) {
 const ns="http://www.w3.org/2000/svg", svg=document.createElementNS(ns,"svg"), p=document.createElementNS(ns,"path");
 svg.setAttribute("viewBox","0 0 24 24");svg.setAttribute("aria-hidden","true");p.setAttribute("d",paths[key]);svg.append(p);el.append(svg);
}
document.querySelectorAll("[data-icon]").forEach(el=>icon(el,el.dataset.icon));
const fields = {
 distance:{key:"title.object_detail_distance",values:{"1":"100%","0.85":"85%","0.75":"75%","0.6":"60%"}},
 stream:{key:"memory.stream_percent",values:{"30":"30%","35":"35%","40":"40%","45":"45%","50":"50%"}},
 "quad-wait":{key:"perf.quad_variant_wait",values:{off:"异步 · 优先流畅",on:"同步等待 · 排查闪块"}},
 base:{key:"frame.base_fps",values:{"20":"20 FPS","30":"30 FPS","40":"40 FPS","60":"60 FPS"}},
 generator:{key:"frame.generator",values:{default:"自动选择",dlss:"DLSS · Streamline",fsr:"FSR",xess:"XeSS",mvfg:"MVFG",goosefg:"GooseFG（实验版）"}},
 generation:{key:"frame.generation"},
 texture:{key:"memory.texture_detail",values:{full:"原始","1 level down":"降低一级","2 levels down":"降低两级"}},
 reflex:{key:"frame.reflex",values:{off:"关闭",on:"开启",boost:"增强"}},
 upscaler:{key:"display.upscaler",values:{dlss:"DLSS",fsr:"FSR",xess:"XeSS",off:"关闭"}},
 sharpening:{key:"display.sharpening",values:Object.fromEntries(Array.from({length:11},(_,i)=>[String(i/10),i?i*10+"%":"关闭"]))},
 quality:{key:"display.mode",values:{native:"原生","ultra quality":"超高质量",quality:"质量",balanced:"平衡",performance:"性能","ultra performance":"超性能"}},
 resolution:{key:"display.resolution",values:Object.fromEntries(["1280x720","1280x800","1664x936","1680x1050","1920x1080","1920x1200","2560x1080","2560x1440","2560x1600","3440x1440","3840x1600","3840x2160","3840x2400","5120x1440","5120x2160"].map(s=>[s,s.replace("x"," × ")]))}
};
let state={config:preview,engine:false,busy:false,components:{}},page="home",loaded=!native,working=false,serial=0,timer;
let audit=null,checking=false,needsSetup=false,auditVersion=0;
const pending=new Map(),sessionId=crypto.randomUUID();
function node(tag,cl,text){const el=document.createElement(tag);if(cl)el.className=cl;if(text!=null)el.textContent=text;return el;}
function notify(text){(document.querySelector("dialog[open]")||document.body).append($("message"));$("message").textContent=text;$("message").hidden=false;clearTimeout(timer);timer=setTimeout(()=>$("message").hidden=true,5500);}
if(native) native.addEventListener("message",e=>{const r=e.data;if(r.event==="exit"){refresh();if(page==="logs")readStats();return;}const p=pending.get(r.ticket);if(!p)return;clearTimeout(p.timeout);pending.delete(r.ticket);if(r.ok)p.resolve(r.data);else p.reject(new Error(r.error));});
function renderOptions(){
 return {consoleModel:$("console-model").value,workers:$("workers").value,prefetch:$("prefetch").value,fsr:$("upscaler").value==="fsr"?$("fsr-version").value:"auto",deviceOptions:readDeviceOptions()};
}
function call(op,extra={}) {
 return new Promise((resolve,reject)=>{const ticket=sessionId+"-"+(++serial);const timeout=setTimeout(()=>{pending.delete(ticket);reject(new Error("窗口未收到运行时回复，请重试。"));},["directory","browse","mods","import","backupSaves","listBackups","heap","drag","exportLog","exportFeedback","updateDownload","readGraphicsShare","exportGraphicsShare","prepareAddon","installMods","nrStatus"].includes(op)?0x7fffffff:45000);
 pending.set(ticket,{resolve,reject,timeout});native.postMessage({op,ticket,language,...(["launch","check"].includes(op)?renderOptions():{}),extension:$("dlss-addon").value,...extra});});
}
const config=()=>state.config||{};
const value=key=>(config().values||{})[key]||"";
const friendly=(field,v)=>fields[field].values[v]||({off:"关闭",default:"默认"}[v])||v||"—";
function memoryAdvice(memory,choice,en){
 if(!memory||!Number.isFinite(memory.commitMiB)||!Number.isFinite(memory.physicalMiB))return "";
 const gib=mb=>(mb/1024).toFixed(1)+" GiB";
 const room=(en?"Free RAM ":"可用内存 ")+gib(memory.physicalMiB)+(en?" · Commit available ":" · 可提交 ")+gib(memory.commitMiB);
 const mode=choice==="off"&&memory.recommendLow?(en?"Low RAM mode recommended (currently off)":"建议开启低内存模式（已手动关闭）"):
  choice==="on"?(en?"Low RAM mode on":"低内存模式已开启"):
  memory.recommendLow?(en?"Low RAM mode recommended (automatic)":"建议使用低内存模式（默认自动启用）"):"";
 const warn=memory.commitMiB<10240?(en?"Check the Windows page file and disk space.":"请检查 Windows 分页文件与磁盘空间。"):
  memory.physicalMiB<4096?(en?"Close unused apps before playing.":"建议先关闭不用的程序。"):"";
 return [room,mode,warn].filter(Boolean).join(" · ");
}
function storageWarning(report,en){
 if(!report)return "";
 const drives=[[report.freeGiB,en?"Cache":"缓存盘"],[report.systemFreeGiB,en?"System":"系统盘"],[report.profileFreeGiB,en?"User data":"用户数据盘"]];
 const low=drives.filter(([v])=>Number.isFinite(v)&&v>=0&&v<20).map(([v,name])=>name+" "+v+" GiB");
 if(!low.length)return "";
 return en?"Free space · "+low.join(" / ")+". Keep 20 GiB free if possible.":low.join(" / ")+" 可用，建议预留 20 GiB。";
}
function home(){
 $("session-caption").textContent=localText("仅下次启动 · 排查与备份","Next launch only · Diagnostics and backup");
 $("once-fg-label").textContent=localText("关闭帧生成","Disable frame generation");
 $("once-mods-label").textContent=localText("跳过内置菜单和 mods 目录","Skip WorldSmith and the mods folder");
 $("once-backup-label").textContent=localText("启动前备份存档","Back up saves before play");
 $("once-help").textContent=localText("独立加载的 VISE 不受影响。备份失败时将暂停启动。","Independent VISE plugins remain active. A failed backup stops launch.");
 for(const id of ["once-fg","once-mods","once-backup"])$(id).disabled=working||state.busy;
 const space=[storageWarning(audit,english()),memoryAdvice(audit?.memory,readDeviceOptions().lowMemory,english())].filter(Boolean).join("  ");
 $("space-hint").hidden=!space;
 $("space-hint").textContent=space;
 const p=config(), gpu=state.adapter;
 const waiting=native&&(!loaded||checking||needsSetup&&(scanBusy||rescan));
 const bad=native&&(!p.game||!state.engine||!state.components.bindings?.ready||audit?.ready===false);
 const tag=!native?"HTML 预览":waiting?"核验中":state.busy?(state.activity||"进程运行中"):bad?"需要处理":needsSetup?"等待确认":"可启动";
 $("connection").lastChild.textContent=tag;
 $("connection").className="status "+(waiting?"":bad?"warn":"ok");
 $("home-gpu").textContent=gpu?gpu.name.replace(/^NVIDIA GeForce |^AMD /i,""):"未识别显卡";
 $("vram").textContent=gpu?gpu.gib+" GiB":"—";
 $("recommend").title=limitedRadeon(gpu)?localText(
  "FSR 平衡 · 30 FPS · 关闭帧生成 · 16:9 最高 1080p · 纹理至少降低一级 · 流送不超过 40% · 保留机型",
  "FSR Balanced · 30 FPS · FG off · 16:9 capped at 1080p · texture detail down at least one level · streaming up to 40% · keep console model"):"";
 $("export-log").title=localText("遇到问题时按 Ctrl+F12 标记，随后立即导出日志。","Press Ctrl+F12 in game to mark a problem, then export the log promptly.");
 $("export-feedback").title=localText("选择一张截图，预览后把截图和脱敏日志保存为本地 ZIP。","Select a screenshot, review it and save it with the redacted log in a local ZIP.");
 $("gpu-name").textContent=gpu?gpu.name+" · "+gpu.gib+" GiB（按专用显存最大的显卡推荐）":"未识别显卡";
 const hint=p.gpuFallback?localText("旧配置中的 DLSS 不适用于此显卡。已临时切换兼容设置，未改写原配置。","DLSS is unavailable on this GPU. Using compatible settings without overwriting your profile."):
  gpu?.upscaler==="fsr"&&value("display.upscaler")==="dlss"&&state.components.fsr?.ready?tr("当前显卡建议使用 FSR 超分。"):"";
 $("gpu-hint").hidden=!hint;
 $("gpu-hint").firstChild.textContent=hint;
 $("setup-fsr").textContent=hint;
 $("check-path").textContent=(p.directory||"尚未指定")+(p.directoryOverridden?"（环境变量指定）":"");
 $("check-device").textContent=(gpu?.name||"未识别显卡")+" · "+$("console-model").selectedOptions[0].textContent+" · "+friendly("upscaler",value("display.upscaler"));
 if(audit?.runtimeOk){
  const modes=[audit.reflectionSafe&&localText("反光兼容","Reflection fix"),audit.shoreSafe&&localText("海滩兼容","Shoreline fix"),audit.serialLighting&&localText("串行光照","Serial lighting")].filter(Boolean);
  if(modes.length)$("check-device").textContent+=" · "+modes.join(" / ");
 }
 $("target-fps").textContent="基础上限 "+friendly("base",value("frame.base_fps"))+"   /   帧生成 "+generationValue();
 $("trainer-dot").hidden=!$("trainer-enabled").checked&&!$("ultimate-enabled").checked;
 updateMachine();
 $("audit").classList.toggle("verified",!!audit?.ready&&!needsSetup);$("audit").classList.toggle("failed",audit?.ready===false);
 $("foot-note").textContent=state.busy?(state.activity||"进程运行中"):needsSetup?"启动前请先完成核验":$("trainer-enabled").checked?localText("WorldSmith 已开启","WorldSmith enabled")+" · F"+$("ws-menu").value:"游戏内   F9 性能显示   /   F10 设置";
 updateActions();
}
function clearAudit(){
 audit=null;checking=false;++auditVersion;
}
async function runChecks(){
 if(checking||working||graphicsWrite||heapPending)return;
 const current=++auditVersion;
 checking=true;audit=null;
 $("space-hint").hidden=true;
 $("progress").textContent=native?"正在核验本机环境…":"使用 Biggoose.exe 进行本机核验";
 for(const id of ["game","runtime","storage"]){
  $("check-"+id).className="check";$("check-"+id).firstElementChild.textContent="…";$("check-"+id+"-msg").textContent=native?"正在检查…":"等待桌面启动器";
 }
 home();
 try{
  if(!native)return;
  const report=await call("check",{input:$("input-mode").value});
  if(current!==auditVersion)return;
  audit=report;
  for(const id of ["game","runtime","storage"]){
   const ok=report[id+"Ok"];
   $("check-"+id).className="check "+(ok?"passed":"failed");
   $("check-"+id).firstElementChild.textContent=ok?"✓":"!";
   $("check-"+id+"-msg").textContent=report[id];
  }
  if(report.runtimeOk)showRepair(false);
 }catch(e){if(current===auditVersion)$("progress").textContent="核验失败 · "+e.message;}
 finally{if(current===auditVersion){checking=false;home();}}
}
let formRevision;
const originalValues={};
function fillForm(){
 formRevision=config().revision;
 for(const [id,key] of Object.entries(localOptions)){
  let saved;
  try {saved=localStorage.getItem(preference(key));}catch{}
  $(id).value=saved||$(id).options[0].value;
  if(!$(id).value)$(id).selectedIndex=0;
 }
 for(const [id,f] of Object.entries(fields)){
  const sel=$(id),v=value(f.key);sel.replaceChildren();
  if(id==="generation"){originalValues[id]=v;setRates(v,true);continue;}
  if(!(v in f.values))sel.add(new Option(v||"未配置",v));
  for(const [k,label] of Object.entries(f.values))sel.add(new Option(label,k));
  originalValues[id]=v;sel.value=v;sel.disabled=!config().exists||!v;
 }
 updateActions();
}
function changes(){
 const change={};
 for(const [id,f] of Object.entries(fields)){
  const v=$(id).value;
  if(v===originalValues[id]||!config().exists||!originalValues[id])continue;
  change[f.key]=v;
 }
 // Save the pair when the visible rate may differ from the INI, including
 // leaving a GooseFG profile that had a higher rate before the 2× cap.
 for(const [left,right] of [["generator","generation"],["upscaler","quality"]]){
  const capped=left==="generator"&&(originalValues.generator==="goosefg"||$("generator").value==="goosefg");
  const a=fields[left].key,b=fields[right].key;
  if((capped||config().gpuFallback)&&(a in change||b in change)&&originalValues[left]&&originalValues[right]){
   change[a]=$(left).value;change[b]=$(right).value;
  }
 }
 return change;
}
function limitedRadeon(gpu){
 return !!gpu?.amd&&gpu.gib>0&&gpu.gib<=8;
}
function suggestedGraphics(){
 const gpu=state.adapter;
 if(!gpu)return;
 const sr=gpu.upscaler==="dlss"&&state.components.dlss?.ready?"dlss":"fsr";
 if(!state.components[sr]?.ready){notify("缺少所需超分组件，请恢复完整安装包。");return;}
 const patch={upscaler:sr,base:"30"};
 if(gpu.amd){
  if(limitedRadeon(gpu)){
   const [w,h]=$("resolution").value.split("x").map(Number);
   if(w>1920&&w*9===h*16)patch.resolution="1920x1080";
   patch.quality="balanced";
   const small=gpu.gib<=6;
   if(small)patch.texture="2 levels down";
   else if($("texture").value==="full")patch.texture="1 level down";
   const cap=small?35:40;
   if(Number($("stream").value)>cap)patch.stream=String(cap);
  }
  if(!maxGeneration($("generator").value))patch.generator="default";
  patch.generation="off";
 }else{
  patch.generator=automaticGenerator(2);patch.generation="2x";
 }
 if(!patch.quality&&$("quality").value==="native"&&$("console-model").value!=="series-x"&&
    !(sr==="dlss"&&seriesSNative.has(patch.resolution||$("resolution").value)))patch.quality="quality";
 return patch;
}
function previewRecommendation(){
 if($("recommend").disabled)return;
 const plan=suggestedGraphics();
 if(!plan)return;
 const L=localText,dialog=$("gpu-preview"),list=$("gpu-options"),apply=$("gpu-apply");
 const version=formRevision,before=fitInputs(),initial=graphicsFit(before);
 const groups=[["upscaler","quality"],["resolution"],["base"],["generator","generation"],["texture"],["stream"]];
 const rows=[],patch=()=>Object.assign({},...rows.filter(row=>row.box.checked).map(row=>row.values));
 list.replaceChildren();
 $("gpu-preview-title").textContent=L("显卡推荐","GPU recommendations");
 $("gpu-preview-device").textContent=state.adapter.name+" · "+state.adapter.gib+" GiB";
 $("gpu-cancel").textContent=L("取消","Cancel");
 apply.textContent=L("应用所选","Apply selected");
 for(const group of groups){
  const ids=group.filter(id=>plan[id]!=null&&plan[id]!==$(id).value);
  if(!ids.length)continue;
  const label=node("label","gpu-choice"),box=node("input"),changes=node("span");
  box.type="checkbox";box.checked=true;box.name=ids[0];
  for(const id of ids){
   const line=node("span","gpu-line");
   line.append(node("span","",settingName(id)),node("strong","",displayOption(id,$(id).value)+" → "+displayOption(id,plan[id])));
   changes.append(line);
  }
  rows.push({box,values:Object.fromEntries(ids.map(id=>[id,plan[id]]))});
  label.append(box,changes);list.append(label);
 }
 const update=()=>{
  const p=patch(),sr=p.upscaler||before.sr,rate=p.generation||before.rate;
  const resolution=p.resolution||before.resolution,quality=p.quality||before.quality;
  const invalid=sr==="off"&&/x$/.test(rate)||quality==="native"&&sr!=="off"&&before.model!=="series-x"&&!(sr==="dlss"&&seriesSNative.has(resolution));
  const gen=activeGenerator(p.generator||$("generator").value,rate);
  const after=graphicsFit({...fitInputs(sr),resolution,quality,rate,generator:gen});
  const fmt=n=>(n/100).toFixed(2);
  $("gpu-estimate").textContent=initial&&after?L("预计显存 ","Estimated VRAM ")+fmt(initial.estimate)+" → "+fmt(after.estimate)+" GiB · "+L("预算 ","Budget ")+fmt(after.budget)+" GiB":"";
  $("gpu-estimate").classList.toggle("over",after?.risk==="over");
  $("gpu-preview-note").textContent=!rows.length?L("当前设置已符合推荐。","Current settings already match."):
   invalid?L("所选组合不兼容，请同时调整超分和关联选项。","Incompatible selection. Adjust upscaling and related options."):
   L("只保存勾选项。显存估算未计入纹理和流送调整，实际占用可按 F9 查看。","Only checked changes are saved. Estimates exclude texture and streaming changes. Check F9 for actual usage.");
  apply.disabled=invalid||!Object.keys(p).length||state.busy||working;
 };
 for(const row of rows)row.box.onchange=update;
 apply.onclick=()=>{
  if(state.busy||working||checking||graphicsWrite||version!==formRevision){
   dialog.close();notify(L("状态已变化，请重新查看推荐。","State changed. Review recommendations again."));return;
  }
  dialog.close();return recommend(patch());
 };
 update();openSheet("gpu-preview");
}
function recommend(plan=suggestedGraphics()){
 if(!plan)return;
 const gpu=state.adapter;
 for(const [id,v] of Object.entries(plan))if(id!=="generation")$(id).value=v;
 if(plan.generation)setRates(plan.generation);
 return persistGraphics().then(saved=>{
  if(saved&&gpu.amd&&graphicsFit(fitInputs())?.risk==="over"){
   if(limitedRadeon(gpu)&&gpu.gib<=6)notify(localText(
    "已降低纹理并限制流式加载。预估仍超预算，实际占用请按 F9 查看。",
    "Reduced textures and capped streaming. Estimated VRAM still exceeds budget. Press F9 to check actual use."));
   else notify(localText("推荐后显存预估仍超预算。建议用 Series S、降低输出分辨率并保持帧生成关闭。",
    "Estimated VRAM still exceeds budget. Try Series S, lower the output resolution and keep frame generation off."));
  }
  return saved;
 });
}
// Serialize native writes. A second selection during I/O edits the live
// controls. Diff again after the new revision arrives, even on A -> B -> A.
let graphicsWrite=null;
function persistGraphics({frameOnly=false}={}){
 if(!frameOnly)normalizePicture();
 updateActions();
 if(graphicsWrite)return graphicsWrite;
 if(!Object.keys(changes()).length)return Promise.resolve(true);
 if(!native){
  Object.assign(config().values,changes());fillForm();home();
  return Promise.resolve(true);
 }
 clearAudit();++lastRefresh;
 const drain=async()=>{
  while(true){
   const patch=changes();
   // A recovery action must not persist a temporary adapter fallback.
   if(frameOnly&&patch["frame.generator"]===originalValues.generator)delete patch["frame.generator"];
   if(!Object.keys(patch).length)return true;
   if(!generationValid())throw Error(tr("当前配置不可用，请重新选择"));
   const next=await call("save",{revision:formRevision,changes:patch});
   state=next;
   formRevision=config().revision;
   for(const [id,field] of Object.entries(fields))originalValues[id]=value(field.key);
   for(const [key,v] of Object.entries(patch))
    if(value(key)!==v)throw Error(tr("配置已在窗口外修改。请刷新配置后重试。"));
  }
 };
 graphicsWrite=drain().catch(async e=>{
  try{state=await call("state");}catch{}
  fillForm();notify(e.message);return false;
 }).finally(()=>{graphicsWrite=null;home();});
 home();
 return graphicsWrite;
}
function updateActions(){
 const dirty=!!graphicsWrite||Object.keys(changes()).length>0;
 const p=config();
 for(const [id,f] of Object.entries(fields))$(id).disabled=working||!p.exists||!originalValues[id];
 for(const id of Object.keys(localOptions))$(id).disabled=working||!p.exists;
 updatePicture();
 updateGeneration();
 deviceOptionsUI.update(false);
 advancedEditor.availability();
 $("fsr-row").hidden=$("upscaler").value!=="fsr";
 $("prefetch-help").textContent=({auto:"保留基础管线和阴影，首次遇到新遮罩可能短暂停顿",off:"启动可能更久，优先减少新场景的等待",lazy:"减少启动编译，首次遇到新场景可能卡顿"})[$("prefetch").value]||"额外预取会增加后台编译开销";
 $("recommend").disabled=working||state.busy||checking||!!graphicsWrite||!p.exists||!state.adapter;
 $("audit").disabled=working||!loaded||!!graphicsWrite;
 $("setup-directory").disabled=!loaded||working||heapPending||dirty||!p.exists||!!p.directoryOverridden||checking;
 $("validate").disabled=working||checking||dirty||heapPending;
 updateSetup();
 $("launch").disabled=needsSetup||working||checking||dirty||!loaded||state.busy||heapPending||!generationValid();
 $("launch").lastChild.textContent=state.busy?"游戏运行中":"启动游戏";
 $("trainer-enabled").disabled=working;
 $("ultimate-enabled").disabled=working||state.busy||!loaded;
 $("console-model").disabled=working||!loaded||checking||!!graphicsWrite;
 $("setup-fsr").hidden=$("gpu-hint").hidden;
 if(typeof addons!=="undefined")addons.refreshKeys();
 heapState();syncControls();syncWorkspace();
}
// Use the same gate for the button, keyboard actions and native confirmation.
// A completed search with zero sources is a valid result for a new player.
function canFinish(){
 return loaded&&languageChosen&&!!audit?.ready&&(!state.adapter?.nvidia||audit.heapOk&&audit.heapBytes>=1073741824)&&!checking&&!working&&!graphicsWrite&&!heapPending&&
  !copying&&(!needsSetup||(scanDone&&!scanBusy&&!rescan))&&!Object.keys(changes()).length;
}
function updateSetup(){
 const waiting=needsSetup&&(scanBusy||rescan);
 const complete=canFinish();
 $("setup-steps").hidden=!needsSetup;
 $("setup").querySelector("[data-dismiss]").hidden=needsSetup;
 $("setup").querySelector("[data-exit]").hidden=!needsSetup;
 for(const btn of $("setup").querySelectorAll("[data-go]"))btn.hidden=needsSetup;
 $("setup-download").hidden=!needsSetup||audit?.gameOk!==false;
 $("fix-config").hidden=!needsSetup||audit?.runtimeOk!==false||!config().exists;
 $("finish").disabled=!complete;
 $("finish").textContent=needsSetup?(checking||waiting?"核验中…":"进入启动台 →"):"完成核验";
 $("back-language").disabled=working||heapPending||!!graphicsWrite;
 if(!audit)return;
 $("progress").textContent=!audit.ready?"请处理标记的项目后重新核验":
  waiting?"正在查找管线和存档…":needsSetup&&!scanDone?"查找未完成，请重新查找":"全部就绪";
 if(audit.storageOk){
  const mark=$("check-storage");
  const failed=needsSetup&&!scanDone&&!waiting;
  mark.className="check "+(waiting?"searching":failed?"failed":"passed");
  mark.firstElementChild.textContent=waiting?"":failed?"!":"✓";
 }
}
function resetSearch(){
 stopUsage(true);vodkaSites=[];needsSetup=true;scanDone=false;sources=[];scanReport=null;
 if(scanBusy)rescan=true;
}
function showRepair(open){
 const panel=$("repair-panel");
 if(!open&&panel.hidden)return;
 const input=$("input-mode").closest(".input-row");
 panel.hidden=!open;
 if(open){
  panel.append($("graphics"),input);
  panel.scrollIntoView({block:"nearest"});
 }else{
  $(page==="display"?"detail-slot":"quick-slot").append($("graphics"));
  $("sl-row").before(input);
 }
}
function exportLog(){return exportDiagnostic(false);}
async function exportDiagnostic(withImage){
 if(!native){notify("请双击 Biggoose.exe 使用此功能。");return;}
 if($("export-log").disabled)return;
 $("export-feedback").disabled=$("export-log").disabled=$("setup-log").disabled=$("recovery-export").disabled=true;
 try{if(await call(withImage?"exportFeedback":"exportLog"))notify(withImage?localText("已保存反馈包。","Feedback ZIP saved."):"已导出运行日志。");}
 catch(e){notify(e.message);}
 finally{$("export-feedback").disabled=$("export-log").disabled=$("setup-log").disabled=$("recovery-export").disabled=false;}
}
function show(key){
 if(working||heapPending||(!loaded&&key!=="home"&&key!=="setup"))return;
 if(page==="keymap"&&key!==page&&keyWritePending()){saveKeys().then(ok=>{if(ok)show(key);});return;}
 if(key==="setup"){
  if(graphicsWrite){graphicsWrite.then(ok=>{if(ok)show(key);});return;}
  if(!languageChosen){openSheet("welcome");tracks.get($("first-language"))?.querySelector("[aria-checked=true]")?.focus();return;}
  openSheet("setup");if(!loaded){$("progress").textContent="正在读取配置";return;}runChecks();if(!scanDone&&!scanBusy)findSources();return;
 }
 if(needsSetup||!Object.hasOwn(pages,key))return;
 if($("setup").open)$("setup").close();
 if(page==="transfer"&&key!==page)stopUsage();
 const editing=key==="home"||key==="display";
 page=key;
 if(key==="transfer"){
  usageById.delete("");
  if(!scanDone&&!scanBusy&&!state.busy)findSources();else renderSources();
 }
 updateActions();
 $("message").hidden=true;
 if(editing&&loaded)loadAdvanced();
 if(key==="display")renderDeviceOptions();
 if(editing){
  const detailed=key==="display";
  $(detailed?"detail-slot":"quick-slot").append($("graphics"));
  $("graphics-title").textContent=detailed?"画面参数":"快捷画面设置";
  $("all-settings").hidden=detailed;
 }
 document.querySelectorAll(".page").forEach(el=>el.hidden=el.id!==key);
 document.querySelectorAll("nav button").forEach(b=>{
  b.classList.toggle("active",b.dataset.page===key);
  if(b.dataset.page===key)b.setAttribute("aria-current","page");
  else b.removeAttribute("aria-current");
 });
 $("heading").textContent=pages[key];
 if(document.activeElement.matches("nav button:not(.active)"))document.querySelector("nav button.active")?.focus({preventScroll:true});
 $("canvas").scrollTop=0;
 if(key==="trainer")showMods();
 if(key==="display")addons.inspect();
 home();
 if(key==="keymap"){sessionLog.stop();return keyEditor();}
 if(key==="logs"){readStats(true);sessionLog.start();}else sessionLog.stop();
}
let lastRefresh=0,opening=null,wakePending=null;
function refresh(){
 if(!native||working||graphicsWrite)return;
 // "open" may verify the full package and query the driver. A second open
 // before it returns would repeat both checks and invalidate the first reply.
 if(loaded)return readState();
 return opening??=readState().finally(()=>{opening=null;});
}
function wake(){
 if(!native||document.hidden)return;
 if(!loaded)return refresh();
 // Restoring a window can fire focus and visibilitychange in the same frame.
 // Clear the slot before reading so later changes still supersede this snapshot.
 return wakePending??=new Promise(resolve=>setTimeout(()=>{
  wakePending=null;
  resolve(document.hidden?undefined:refresh());
 },32));
}
async function readState(){
 const order=++lastRefresh;
 try{
  let remembered="";
  if(!loaded&&languageChosen){try{remembered=localStorage.getItem(setupKey)||"";}catch{}}
  const next=loaded?await call("state"):await call("open",{remembered});
  if(order!==lastRefresh||working||graphicsWrite)return;
  const dirty=Object.keys(changes()).length>0;
  const first=!loaded;
  const busyChanged=state.busy!==next.busy;
  const folderChanged=state.config?.directory!==next.config?.directory;
  const modified=state.config?.revision!==next.config?.revision||state.config?.directory!==next.config?.directory||JSON.stringify(state.components)!==JSON.stringify(next.components)||state.engine!==next.engine;
  const activityChanged=state.activity!==next.activity||state.lastRun!==next.lastRun||
   state.lastExit!==next.lastExit||state.lastHadFg!==next.lastHadFg||state.graphicsFault!==next.graphicsFault||state.gpuEvidence!==next.gpuEvidence||state.commitFailure!==next.commitFailure;
  state=next;
  if(!first&&!busyChanged&&!modified&&!activityChanged&&loaded)return;
  if(first){
   $("console-model").value=next.consoleModel==="series-x"?"series-x":"series-s";
   $("trainer-enabled").checked=next.trainerEnabled===true;
   $("ultimate-enabled").checked=next.ultimateEnabled===true;
  }
  if(first||(!dirty&&modified))fillForm();
  loaded=true;
  if(first){
   needsSetup=!next.confirmed||!languageChosen||!config().game||!state.engine||!state.components.bindings?.ready;
   if(needsSetup)show("setup");else if($("setup").open)$("setup").close();
   for(const el of document.querySelectorAll("aside,main,footer"))el.inert=false;
  }else if(modified){
   clearAudit();if(folderChanged)resetSearch();
   if((folderChanged||$("setup").open)&&!$("welcome").open)show("setup");
  }
  home();if(first||busyChanged||folderChanged)loadAdvanced();if(page==="transfer"&&busyChanged){stopUsage(true);if(!state.busy&&!scanDone&&!scanBusy)findSources();else renderSources();}
  if(first){
   call("updateHealthy").catch(()=>{});
   if(!needsSetup)launcherUpdates.automatic();
  }
 }catch(e){
  if(!loaded){needsSetup=true;home();show("setup");$("progress").textContent="核验失败 · "+e.message;}
  notify(e.message);
 }
}
function pKey(){return "2.0-guided|"+(config().directory||"");}
async function operate(op){
 if(advancedWritePending()&&!(await flushAdvanced()))return;
 if(!loaded||working||heapPending||(needsSetup&&op!=="directory"))return;
 if(op==="launch"&&keyWritePending()&&!(await saveKeys()))return;
 if(graphicsWrite&&!(await graphicsWrite))return;
 if(op==="launch"&&(audit?.ready===false||!state.engine||!config().game||!state.components.bindings?.ready)){show("setup");return;}

 if(working)return;
 if(!native){notify("请双击 Biggoose.exe 使用此功能。");return;}
 if(op==="launch")stopUsage();
 working=true;++lastRefresh;home();
 try{
  if(op==="directory"){
   const before=config().directory;
   state=await call(op,{revision:formRevision});clearAudit();if(before!==config().directory)resetSearch();fillForm();loadAdvanced();
  }else if(op==="edit"){await call(op);}
  else {
   state=await call(op,{skipFg:$("once-fg").checked?"on":"off",skipMods:$("once-mods").checked?"on":"off",saveFirst:$("once-backup").checked?"on":"off",trainerCorner:$("trainer-corner").value,overlay:$("overlay").value,ghost:$("ghost").value,trainer:$("trainer-enabled").checked?"on":"off",input:$("input-mode").value});
   if(op==="launch"){
    for(const id of ["once-fg","once-mods","once-backup"])$(id).checked=false;
    clearAudit();
    if($("collapse").checked)call("collapse").catch(()=>{});
   }
   notify("游戏进程已启动。");
  }
 }catch(e){if(op==="launch"&&!state.busy){working=false;show("setup");}notify(e.message);}
 finally{
  working=false;home();
  if(op==="directory"&&$("setup").open)show("setup");
 }
}
document.querySelectorAll("[data-page],[data-go]").forEach(b=>b.onclick=()=>show(b.dataset.page||b.dataset.go));
for(const id of Object.keys(fields))$(id).onchange=persistGraphics;
for(const [id,op] of [["setup-directory","directory"],["launch","launch"],["edit","edit"]])$(id).onclick=()=>operate(op);
$("export-log").onclick=$("setup-log").onclick=$("recovery-export").onclick=exportLog;
$("export-feedback").onclick=()=>exportDiagnostic(true);
for(const [id,key] of Object.entries(localOptions))$(id).onchange=()=>{
 if(["input-mode","dlss-addon","workers","fsr-version","prefetch"].includes(id))clearAudit();
 home();
 try{localStorage.setItem(preference(key),$(id).value);}
 catch{notify("当前窗口无法记住本机设置。");}
};
$("recommend").onclick=previewRecommendation;
$("fit-apply").onclick=applyMemoryFit;
async function rememberLaunch(){
 home();
 if(!native)return;
 try{
  await call("saveLaunch",{ultimate:$("ultimate-enabled").checked?"on":"off",consoleModel:$("console-model").value,trainer:$("trainer-enabled").checked?"on":"off"});
  state.ultimateEnabled=$("ultimate-enabled").checked;
 }catch{$("ultimate-enabled").checked=state.ultimateEnabled===true;home();notify("当前窗口无法记住本机设置。");}
}
$("trainer-enabled").onchange=rememberLaunch;
$("ultimate-enabled").onchange=()=>{clearAudit();return rememberLaunch();};
$("console-model").onchange=()=>{clearAudit();return rememberLaunch();};
$("validate").onclick=async()=>{
 if(working||checking||graphicsWrite)return;
 clearAudit();home();
 await refresh();if(!loaded)return;await runChecks();
 if(needsSetup&&!scanDone&&!scanBusy)findSources();
};
$("fix-config").onclick=()=>showRepair(true);
$("finish").onclick=async()=>{
 if(!$("setup").open||!canFinish())return;
 if(needsSetup){
  working=true;++lastRefresh;home();
  try{
   await call("finishSetup",{revision:formRevision,input:$("input-mode").value});
   try{localStorage.setItem(setupKey,pKey());}catch{notify("无法记住核验状态，下次启动将重新核验。");}
   needsSetup=false;
  }catch(e){
   clearAudit();working=false;resetSearch();await refresh();show("setup");notify(e.message);return;
  }finally{working=false;home();}
 }
 showRepair(false);$("setup").close();home();
 launcherUpdates.automatic();
};
$("gpu-action").onclick=()=>{
 if(working)return;
 show("display");
 if(config().gpuFallback){scrollToOption($("upscaler"));return;}
 if(state.adapter?.upscaler==="fsr"&&value("display.upscaler")==="dlss"&&state.components.fsr?.ready){
  $("upscaler").value="fsr";
  if($("generator").value==="dlss"){$("generator").value="fsr";setRates("off");}
  persistGraphics();
 }else $("workers").scrollIntoView({block:"center"});
};
if(native)for(const el of document.querySelectorAll("aside,main,footer"))el.inert=true;
sessionLog.connect();connectDesktop();connectWorkspace();launcherUpdates.connect();connectControls();fillForm();home();show("home");refresh();
window.addEventListener("focus",wake);
document.addEventListener("visibilitychange",()=>{if(!document.hidden){wake();if(page==="logs")readStats();}});
setInterval(async()=>{
 if(!native||document.hidden||working||checking||heapPending)return;
 const active=state.busy;
 await wake();
 if(page==="logs")readStats();
 if(page==="trainer"&&active!==state.busy)showMods();
},5000);
