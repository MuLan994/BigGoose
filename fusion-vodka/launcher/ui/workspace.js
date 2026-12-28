"use strict";
const english=()=>language==="en";
function localText(zh,en){return english()?en:zh;}
function settingName(id){
 const label=$(id)?.labels?.[0]||document.querySelector('label[for="'+id+'"]');
 return label?.firstChild.textContent.trim()||id;
}
function scrollToOption(el){
 if(!el)return;
 el.scrollIntoView({block:"center",behavior:matchMedia("(prefers-reduced-motion: reduce)").matches?"instant":"smooth"});
 const target=el.closest(".form-row,.lib,.card-head,.panel")||el;
 target.animate([{boxShadow:"0 0 0 2px #89caff"},{boxShadow:"0 0 0 2px transparent"}],{duration:1200});
 const control=tracks.get(el)?.querySelector('input[type="range"],[tabindex="0"]')||el;
 if(control.getClientRects().length)control.focus({preventScroll:true});
}
function focusPage(p,id){
 if(page!==p&&page==="keymap"&&keyWritePending()){saveKeys().then(ok=>{if(ok)focusPage(p,id);});return;}
 if(page!==p)show(p);
 if(page!==p)return;
 const el=$(id);
 const details=el?.closest("#device-options details,#session-tools");
 if(details&&!details.open)details.open=true;
 if(el&&!el.closest("[hidden]:not(select)"))scrollToOption(el);
 else if(id==="ghost"||id==="fsr-version"){
  scrollToOption($(id==="ghost"?"generator":"upscaler"));
  notify(id==="ghost"?"启用 MVFG 后可调整拖影抑制。":"选择 FSR 超分后可调整版本。");
 }
}
function commandList(){
 const result=[];
 const add=(name,group,icon,run,alias="")=>result.push({name,group,icon,run,alias});
 const go=(key,id)=>()=>focusPage(key,id);
 const group=tr("画面与性能");
 add(tr("启动核验"),tr("游戏目录与文件"),"shield",()=>show("setup"),"check setup verify folder 游戏路径 文件检查");
 add(tr("按键映射"),group,"keyboard",()=>show("keymap"),"bindings keyboard controls 按键 键位 鼠标");
 add(tr("运行日志"),"Biggoose","pulse",()=>show("logs"),"FPS 帧率 性能 统计 运行日志 performance stats");
 add(localText("检查更新","Check for updates"),"Biggoose","download",()=>launcherUpdates.open(),"版本 发布 更新 version update release");
 add(tr("导出运行日志"),"Biggoose","log",exportLog,"日志 反馈 导出 log export");
 add(tr("数据迁移"),tr("缓存与存档"),"folder",()=>show("transfer"),"import saves pipeline render 导入 渲染管线 存档 备份");
 add(tr("模组"),localText("载具与人物","WorldSmith")+" · F"+$("ws-menu").value,"pad",()=>show("trainer"),"trainer mods F4 模组");
 add(localText("仅下次启动","Next launch only"),tr("启动台"),"shield",go("home","once-fg"),"排查 关闭帧生成 备份 跳过模组 recovery fg backup clean");
 add(localText("导入模组包","Import mod pack"),tr("模组"),"download",go("trainer","pack-import"),"VISE Luau ViceHook 房产 宠物 模组包 mods pack housing");
 add(localText("备份存档","Back up saves"),tr("数据迁移"),"folder",go("transfer","snapshot-new"),"存档 恢复 saves backup");
 add(localText("下载与导入模组","Download or import mods"),tr("模组"),"download",go("trainer","mod-import"),"mods zip dll asi ViceHook Spotify 模组 插件");
 add(localText("DLSS 5 神经渲染","DLSS 5 Neural Rendering"),group,"download",go("display","nr-refresh"),"nr opennr model runtime 模型 导入 下载");
 add(localText("主机档位","Console model"),tr("启动台"),"pad",go("home","console-model"),"Xbox Series S Series X 主机 机型 档位 console");
 if(state.adapter?.nvidia)add(tr("NVIDIA 着色器堆"),group,"chip",()=>{show("setup");$("heap-row").scrollIntoView({block:"center"});},"shader cache 2048 着色器缓存 显存");
 add(tr("恢复上次画面设置"),group,"history",restoreGraphics,"recover backup rollback 还原 回退");
 for(const [id,zh,en,alias] of [
  ["reflectionFix","反光拖影修正","Reflection trails","反射 镜面 车漆 重影 组合修复 ghosting pingpong"],
  ["shoreFix","海滩与水面闪烁","Shoreline flicker","沙滩 海水 水面 黑块 组合修复 beach black water tiles"],
  ["shadowSync","光影稳定性","Lighting stability","阴影 串行 光源 衣服 闪烁 物体闪烁 忽明忽暗 材质闪烁 lighting split shadow flickering objects"],
  ["urgentReads","紧急纹理读取","Urgent texture reads","高速 驾驶 贴图 载入 streaming driving DirectStorage"],
  ["audioTiming","音频卡顿诊断","Audio timing","声音 断音 爆音 卡顿 audio sound stutter crackling"]
 ])add(localText(zh,en),group,"display",go("display","device-"+id),zh+" "+en+" "+alias);
 for(const id of [...Object.keys(fields),"dlss-addon","prefetch","input-mode","workers","overlay","ghost","fsr-version"]){
  if(id==="reflex"&&!state.adapter?.nvidia)continue;
  const alias=({upscaler:"DLSS FSR XeSS TAAU 关闭 off", "dlss-addon":"MFG INT8 3060 DLSS 帧生成", generator:"DLSS FSR XeSS MVFG GooseFG Streamline 后端",generation:"生成倍数 2x 6x multiplier",stream:"vram 显存",distance:"LOD 视距",prefetch:"PSO 卡顿 pipeline 管线",overlay:"FPS F9 帧率",base:"FPS cap 限帧",texture:"mip 显存",resolution:"1080p 4K", "quad-wait":"阴影 闪块 flicker", "input-mode":"controller SDL HID 手柄"})[id]||"";
  add(settingName(id),group,"display",go("display",id),id+" "+alias);
 }
 return result;
}
function connectSearch(){
 const box=$("query"),list=$("results");
 let cursor=0,commands=[];
 function highlight(n){
  if(!list.children.length)return;
  cursor=(n+list.children.length)%list.children.length;
  [...list.children].forEach((el,k)=>el.classList.toggle("chosen",k===cursor));
  list.children[cursor].scrollIntoView({block:"nearest"});
 }
 function filter(){
  const parts=box.value.toLowerCase().trim().split(/\s+/);
  list.replaceChildren();
  for(const cmd of commands.filter(c=>parts.every(q=>(c.name+" "+c.group+" "+c.alias).toLowerCase().includes(q)))){
   const btn=node("button","command"),glyph=node("b");
   glyph.dataset.icon=cmd.icon;icon(glyph,cmd.icon);
   btn.append(glyph,node("strong","",cmd.name),node("small","",cmd.group));
   btn.onclick=()=>{$("palette").close();cmd.run();};
   list.append(btn);
  }
  if(!list.children.length)list.append(node("p","empty","没有找到匹配项"));
  highlight(0);
 }
 $("search").onclick=()=>{
  if(working||document.querySelector("dialog[open]"))return;
  box.value="";commands=commandList();
  openSheet("palette");filter();box.focus();
 };
 box.oninput=filter;
 box.onkeydown=e=>{
  if(e.isComposing)return;
  if(["ArrowDown","ArrowUp","Enter"].includes(e.key))e.preventDefault();
  if(e.key==="Enter")list.children[cursor]?.click();
  else if(e.key==="ArrowDown"||e.key==="ArrowUp")highlight(cursor+(e.key==="ArrowUp"?-1:1));
 };
 window.addEventListener("keydown",e=>{
  if(e.isComposing||e.altKey||document.querySelector("dialog[open]"))return;
  if(e.ctrlKey&&e.key.toLowerCase()==="k"){e.preventDefault();$("search").click();}
  if(e.ctrlKey&&e.key.toLowerCase()==="s")e.preventDefault();
 });
}
function displayOption(id,v){
 if(id==="generation"&&/^[2-6]x$/.test(v))return v[0]+"×";
 if(v==="default"&&id==="generation")return tr("沿用游戏");
 return tr(fields[id]?.values?.[v]||({off:"关闭",default:"默认"}[v])||v||"—");
}
async function restoreGraphics(){
 if(!native||working)return;
 if(graphicsWrite&&!(await graphicsWrite))return;
 try{
  const previous=await call("previousGraphics");
  if(!Object.keys(previous).length){notify("首次保存画面设置后可在这里恢复。");return;}
  if(working||graphicsWrite||Object.keys(changes()).length||document.querySelector("dialog[open]"))return;
  show("display");
  for(const [id,field] of Object.entries(fields)){
   const v=previous[field.key];
   if(!originalValues[id]||!v)continue;
   if(id==="generation"){setRates(v,true);continue;}
   if(!Array.from($(id).options).some(o=>o.value===v&&(!o.disabled||id==="quality"))){
    fillForm();notify("当前设备不支持上次设置，未作更改。");return;
   }
   $(id).value=v;
  }
  normalizePicture();updateActions();
  if(!Object.keys(changes()).length){notify("当前画面设置与备份一致。");return;}
  if(!generationValid()){fillForm();notify("当前设备不支持上次设置，未作更改。");return;}
  if(await persistGraphics())notify("已恢复上次画面设置。");
 }catch(e){notify(e.message);}
}
// Offer a single-variable comparison after a GPU error. Never infer its cause
// from the exit code or change settings just because a previous launch failed.
let dismissedGpuRun="";
function syncGpuRecovery(dirty){
 const box=$("gpu-recovery"),code=state.lastExit;
 if((!code||state.busy)&&dismissedGpuRun==="unknown")dismissedGpuRun="";
 const memory=!!code&&state.commitFailure===true;
 box.hidden=!loaded||needsSetup||state.busy||(!memory&&!state.graphicsFault&&!/^0x887a00(?:05|06|07|20)$/i.test(code))||
  dismissedGpuRun===(state.lastRun||"unknown");
 if(box.hidden)return;
 const retry=$("retry-once");
 retry.hidden=memory||!state.graphicsFault||state.lastHadFg===false;
 retry.disabled=working||dirty||checking||!!graphicsWrite||heapPending;
 retry.textContent=localText("仅本次关闭帧生成并重试","Retry once without FG");
 retry.onclick=()=>{if(!retry.disabled&&!retry.hidden){$("once-fg").checked=true;$("session-tools").open=true;operate("launch");}};
 const fg=$("recovery-fg"),dred=$("recovery-dred"),rate=$("generation").value;
 if(memory){
  fg.hidden=dred.hidden=true;
  $("recovery-title").textContent=localText("上次运行时 Windows 无法分配内存","Windows could not allocate memory during the last run");
  $("recovery-note").textContent=localText(
   "请关闭不用的程序，检查磁盘剩余空间，将虚拟内存设为系统管理并重启。可在「渲染与诊断」中开启低内存模式。",
   "Close unused apps, check disk space, set the Windows page file to system managed and restart. Try Low RAM mode in Rendering and diagnostics.");
  return;
 }
 fg.hidden=$("generation").disabled||!(/^[2-6]x$/.test(rate)||rate==="default"&&state.lastHadFg===true);
 dred.hidden=["hw","on"].includes(readDeviceOptions().gpuCrashDiagnostics);
 fg.disabled=dred.disabled=working||checking||dirty||!!graphicsWrite||heapPending;
 if(state.graphicsFault){
  $("recovery-title").textContent=localText("上次运行发生图形异常 · ","Graphics exception · ")+state.graphicsFault;
  $("recovery-note").textContent=localText("调用栈只能定位异常现场。建议保持画质不变，先单独复测帧生成。","The stack identifies where the fault occurred. Test frame generation separately with the same graphics settings.");
  return;
 }
 const reason={
  relay:["GPU 提交等待超时","GPU queue timed out"],pageFault:["GPU 页面错误","GPU page fault"],
  hung:["驱动报告 GPU 挂起","Driver reported a GPU hang"],reset:["驱动报告设备重置","Driver reported a reset"],
  removed:["驱动报告设备移除","Driver reported device removal"],driver:["驱动内部错误","Internal driver error"]
 }[state.gpuEvidence];
 $("recovery-title").textContent=(reason?localText(...reason):localText("上次运行遇到显卡错误","GPU error on last run"))+" · "+code;
 $("recovery-note").textContent=!fg.hidden&&state.lastHadFg!==false?
  localText("可先关闭帧生成，在同一场景复测。","Try the same scene with frame generation off."):
  localText("若问题再次出现，请导出运行日志。","If the error returns, export the log from that run.");
 fg.textContent=localText("关闭帧生成","Turn off frame generation");
 dred.textContent=localText("开启基础诊断","Enable basic diagnostics");
}
function syncWorkspace(){
 launcherUpdates.sync();
 settingsHistory.sync();
 const count=Object.keys(changes()).length;
 syncGpuRecovery(count);
 $("saved-state").textContent=graphicsWrite?localText("保存中…","Saving…"):localText("自动保存","Auto-save");
 $("saved-state").classList.toggle("writing",!!graphicsWrite);
 $("collapse").disabled=working;
 advancedEditor.syncMode();
 $("restore-settings").disabled=working||!loaded||!native||!!graphicsWrite;
 $("search").disabled=working||!loaded;
 const sr=$("upscaler").value,mode=$("quality").value;
 const effective=mode==="native"&&!allowsNative()?"quality":mode;
 const name=sr==="off"?localText("游戏默认 · TAAU","Game default · TAAU"):displayOption("upscaler",sr)+" "+(effective==="native"&&sr==="dlss"?"DLAA":displayOption("quality",effective));
 const summary=[$("resolution").value.replace("x"," × "),name];
 const fg=$("generation").value,backend=activeGenerator($("generator").value,fg);
 const cap=$("base").value;
 if(cap)summary.push(localText("基础上限 ","Base cap ")+cap+" FPS");
 if(sr!=="off"&&/^[2-6]x$/.test(fg))summary.push((backend==="default"?"FG":backend==="dlss"&&$("dlss-addon").value!=="stock"?($("dlss-addon").value==="mfg"?"DLSS MFG":"DLSS INT8"):generatorName(backend))+" "+fg[0]+"×");
 $("render-summary").replaceChildren(...summary.filter(Boolean).map(t=>node("span","",t)));
 if(count)$("target-fps").textContent=localText("基础上限 ","Base cap ")+cap+" FPS   /   "+localText("帧生成 ","FG ")+displayOption("generation",fg);
}
function connectWorkspace(){
 settingsHistory.connect();
 connectSearch();
 const dismissKey=preference("dismissed-gpu-run");
 try{dismissedGpuRun=localStorage.getItem(dismissKey)||"";}catch{}
 $("recovery-dismiss").onclick=()=>{
  dismissedGpuRun=state.lastRun||"unknown";
  if(state.lastRun)try{localStorage.setItem(dismissKey,state.lastRun);}catch{}
  $("gpu-recovery").hidden=true;
 };
 $("recovery-fg").onclick=async()=>{
  if($("gpu-recovery").hidden||$("recovery-fg").hidden||$("recovery-fg").disabled)return;
  $("generation").value="off";
  if(await persistGraphics({frameOnly:true})&&value("frame.generation")==="off")
   notify(localText("已关闭帧生成，可从启动台恢复上次画面设置。","Frame generation off. Restore the previous graphics settings on Home to undo."));
 };
 $("recovery-dred").onclick=()=>{
  if($("gpu-recovery").hidden||$("recovery-dred").hidden||$("recovery-dred").disabled)return;
  renderDeviceOptions();
  const sel=$("device-gpuCrashDiagnostics");
  sel.value="hw";sel.onchange();
 };
 for(const btn of document.querySelectorAll("[data-jump]"))btn.onclick=()=>{
  const target=$(btn.dataset.jump);target.scrollIntoView({block:"start"});
 };
 $("restore-settings").onclick=restoreGraphics;
 try{$("collapse").checked=localStorage.getItem(preference("collapse"))!=="off";}catch{}
 $("fullscreen").onchange=()=>advancedEditor.setFullscreen($("fullscreen").checked);
 $("collapse").onchange=()=>{
  try{localStorage.setItem(preference("collapse"),$("collapse").checked?"on":"off");}catch{notify("当前窗口无法记住本机设置。");}
 };
}
