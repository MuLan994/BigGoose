"use strict";
// Local launch preferences are independent of the title's settings.ini.
// Only explicitly saved overrides are sent to the child process.
const deviceOptionsUI=(()=>{
 const toggles=[["off","关","Off"],["on","开","On"]];
 const languages=[
  ["auto","跟随系统","System language"],["en-US","English"],["fr-FR","Français"],
  ["de-DE","Deutsch"],["it-IT","Italiano"],["es-ES","Español (España)"],
  ["es-MX","Español (Latinoamérica)"],["pt-BR","Português (Brasil)"],
  ["pt-PT","Português (Portugal)"],["ru-RU","Русский"],["pl-PL","Polski"],
  ["ko-KR","한국어"],["zh-CN","简体中文"],["zh-TW","繁體中文"]
 ];
 const groups=[
  ["游戏启动","Game startup",[
   ["gameLanguage","游戏语言","Game language","与启动器语言分开设置","Independent of the launcher language",languages],
   ["skipIntro","跳过开场动画","Skip intro movies","直接进入游戏启动流程","Skip opening movies at launch"],
   ["weatherFix","动态天气修复","Dynamic weather fix","实验功能。天气停止变化时再开启","Experimental. Try if weather stops changing."]
  ]],
  ["显示与同步","Display and sync",[
   ["ultrawide","超宽屏适配","Ultrawide","特殊分辨率仍会自动适配画面比例","Custom resolutions still get aspect fixes"],
   ["vsync","垂直同步","VSync","减少画面撕裂，可能增加输入延迟","Reduces tearing but may add input delay"],
   ["allowTearing","允许画面撕裂","Allow tearing","垂直同步开启时此项暂停生效","Inactive while VSync is on"]
  ]],
  ["渲染与诊断","Rendering and diagnostics",[
   ["lowMemory","低内存模式","Low RAM mode","默认在 16 GiB 及以下或内存紧张时自动启用。限制编译并发和预取，首次编译可能更久。","Auto on up to 16 GiB or when memory is tight. Limits compilation and prefetch. First launch may take longer."],
   ["reflectionFix","反光拖影修正","Reflection trails","车漆、镜面和湿地面重影时用兼容模式。默认已启用，外部设置优先。","Use Safe for trails on cars, mirrors and wet roads. Default is safe unless overridden externally.",
    [["safe","兼容","Safe"],["original","原路径","Original"]]],
   ["shoreFix","海滩与水面闪烁","Shoreline flicker","默认仅修正特定图块。海岸仍有黑块时试全局兼容，可能降低帧率。","Default targets specific tiles. For black patches try broad compatibility. May reduce FPS.",
    [["targeted","定向","Targeted"],["safe","全局兼容","Broad"]]],
   ["shadowSync","光影稳定性","Lighting stability","物体忽明忽暗时先关帧生成。仍闪可试串行，重启游戏生效，可能降低帧率。","For flickering objects, disable frame generation first. If it persists, try Serial and restart. FPS may drop.",
    [["full","加强同步","Sync"],["serial","串行","Serial"],["parallel","并行","Parallel"]]],
   ["urgentReads","紧急纹理读取","Urgent texture reads","高速移动时贴图持续加载缓慢可试开启。仅影响自动调度，可能增加 CPU 竞争。","Try for late textures during fast travel. Auto scheduling only. May increase CPU contention."],
   ["motionGuard","高速防重影","Fast motion","AMD 使用 FSR 插帧时，高速移动或连续快速转向会暂停插帧，镜头稳定后自动恢复。","With AMD and FSR FG, fast travel or sustained rapid turns pause interpolation. It resumes once the camera settles.",
    [["adaptive","自适应","Adaptive"],["off","关闭","Off"]]],
   ["asyncCompute","主机异步计算队列","Host async compute queue","驱动不稳定时可尝试关闭","Try disabling if the driver is unstable"],
   ["dlssPreset","DLSS 模型预设","DLSS model preset","仅用于 DLSS 超分，内核默认为 K","DLSS upscaling only. Runtime default is K.",
    ["M","L","K","J","E","D","C","B","A"].map(v=>[v,v])],
   ["mipBias","纹理采样偏移","Sampler mip bias","与游戏内偏移叠加。值越低，闪烁风险越高","Adds to in-game bias. Lower values may shimmer.",
    [["auto","按缩放自动","Auto by scale"],["auto-soft","柔和自动","Auto soft"],
     ...["-2","-1.5","-1","-0.75","-0.5","-0.25","0","0.25","0.5","0.75","1","1.5","2"].map(v=>[v,Number(v)>0?"+"+v:v])]],
   ["audioTiming","音频卡顿诊断","Audio timing","重启游戏后记录解码、混响的排队和处理耗时。不会录音，排查后可关闭。","Restart the game to log queue and processing times for decoding and reverb. No audio is recorded."],
   ["gpuCrashDiagnostics","显卡崩溃诊断","GPU crash details","基础模式记录显卡故障和亮度异常。若闪退后日志没有命令列表，可改用详细模式重启复测，可能降低性能。","Basic records GPU faults and abnormal brightness. If a crash report has no command lists, restart with Full for more detail. This may reduce performance.",
    [["off","关","Off"],["hw","基础","Basic"],["on","详细","Full"]]]
  ]],
  ["DualSense 手柄","DualSense controller",[
   ["dsTriggers","自适应扳机","Adaptive triggers","原生手柄通道可用","Available with native input"],
   ["dsTriggerStrength","扳机力度","Trigger strength","需开启自适应扳机","Requires adaptive triggers",
    [["weak","弱","Weak"],["medium","中","Med"],["strong","强","High"]]],
   ["dsLightbar","灯条颜色","Light bar","原生手柄通道可用","Available with native input",
    [["dynamic","随游戏变化","Dynamic"],["off","关闭","Off"],["blue","蓝色","Blue"],["red","红色","Red"],
     ["amber","琥珀色","Amber"],["magenta","洋红色","Magenta"],["white","白色","White"]]],
   ["dsHaptics","USB 触觉反馈","USB haptics","通过 USB 连接以获得细腻反馈","Connect via USB for detailed feedback"]
  ]]
 ];
 const fields=groups.flatMap(g=>g[2]);
 const key=()=>preference("device-options-v1");
 const bundle={reflectionFix:"safe",shoreFix:"safe",shadowSync:"serial"};
 const backupKey=()=>preference("lighting-before-compatibility");
 let previous;
 function readBackup(){
  if(previous!==undefined)return previous;
  previous=null;
  try{
   const raw=JSON.parse(localStorage.getItem(backupKey())||"null");
   if(raw&&typeof raw==="object"&&!Array.isArray(raw)){
    previous={};
    for(const [name,,,,,values] of fields)
     if(Object.hasOwn(bundle,name)&&values.some(([v])=>v===raw[name]))previous[name]=raw[name];
   }
  }catch{}
  return previous;
 }
 function remember(previousValues){
  previous=previousValues;
  try{
   if(previous===null)localStorage.removeItem(backupKey());
   else localStorage.setItem(backupKey(),JSON.stringify(previous));
  }catch{}
 }
 function setBundle(restore){
  const prefs=choices();
  if(!restore&&!readBackup())
   remember(Object.fromEntries(Object.keys(bundle).filter(k=>prefs[k]).map(k=>[k,prefs[k]])));
  const next=restore?readBackup():bundle;
  if(!next)return;
  for(const name of Object.keys(bundle)){
   if(next[name])prefs[name]=next[name];else delete prefs[name];
   $("device-"+name).value=next[name]||"";
  }
  if(restore)remember(null);
  store();
 }
 const label=(zh,en)=>language==="en"&&en?en:zh;
 let saved;
 function choices(){
  if(saved)return saved;
  saved={};
  try{
   const raw=JSON.parse(localStorage.getItem(key())||"{}");
   for(const [name,,,,,values=toggles] of fields)
    if(values.some(([v])=>v===raw?.[name]))saved[name]=raw[name];
  }catch{/* Storage may be unavailable. Local changes still work for this session. */}
  return saved;
 }
 function inactive(name){
  if(name==="motionGuard"){
   const rate=$("generation").value;
   return !state.adapter?.amd||rate==="off"||$("upscaler").value==="off"||activeGenerator($("generator").value,rate)!=="fsr";
  }
  if(name==="allowTearing")return choices().vsync==="on";
  if(name==="dlssPreset")return state.adapter?.nvidia===false||["fsr","xess","off"].includes($("upscaler")?.value);
  if(["dsTriggers","dsTriggerStrength","dsLightbar"].includes(name)&&$("input-mode")?.value==="sdl")return true;
  return name==="dsTriggerStrength"&&choices().dsTriggers==="off";
 }
 function read(){
  return Object.fromEntries(Object.entries(choices()).filter(([name])=>!inactive(name)));
 }
 function update(sync=true){
  const root=$("device-options");
  if(!root?.firstChild)return;
  for(const [name] of fields){
   const sel=$("device-"+name);
   sel.disabled=inactive(name);
   sel.closest(".form-row").classList.toggle("device-muted",sel.disabled);
  }
  const count=Object.keys(choices()).length;
  $("apply-lighting-fix").disabled=Object.entries(bundle).every(([key,value])=>choices()[key]===value);
  $("undo-lighting-fix").hidden=!readBackup();
  $("device-reset").disabled=!count;
  $("device-status").textContent=count
    ?label("已自定义 "+count+" 项 · 下次启动生效",count+" customized · Next launch")
    :label("默认沿用现有设置","Uses existing settings");
  if(sync)syncControls();
 }
 function store(){
  try{localStorage.setItem(key(),JSON.stringify(choices()));}
  catch{notify(label("无法保存本机偏好，本次窗口内仍可使用。","Storage unavailable. Changes apply to this window only."));}
  clearAudit();update();home();
 }
 function render(){
  const root=$("device-options");
  if(!root)return;
  if(root.firstChild&&root.dataset.language===language){update();return;}
  const expanded=[...root.querySelectorAll("details")].map(d=>d.open);
  const panel=node("section","panel integration");
  const header=node("div","card-head"),status=node("small"),reset=node("button","link",label("仅重置本组","Reset this group"));
  reset.type="button";reset.id="device-reset";status.id="device-status";
  reset.onclick=()=>{
   saved={};
   remember(null);
   for(const sel of root.querySelectorAll("select"))sel.value="";
   store();
  };
  header.append(node("h3","",label("启动与设备","Launch and devices")),status,reset);
  panel.append(header);
  for(const [index,[zh,en,items]] of groups.entries()){
   const details=node("details"),summary=node("summary"),grid=node("div","fields");
   details.open=expanded[index]??false;
   summary.append(node("strong","",label(zh,en)),node("span","",String(items.length)));
   if(items.some(([name])=>name==="reflectionFix")){
    const tools=node("div","lighting-tools");
    tools.append(node("small","",label(
     "组合修复会启用反光兼容、海滩全局兼容和串行光照，仅影响大鹅。下次启动可能重编着色器，串行光照可能降低帧率。",
     "Applies safe reflections, broad shoreline compatibility and serial lighting to BigGoose only. Next launch may rebuild shaders. Serial lighting may lower FPS.")));
    for(const [id,text,undo] of [
     ["apply-lighting-fix",label("应用组合修复","Apply all three"),false],
     ["undo-lighting-fix",label("撤销组合修复","Undo changes"),true]]){
     const b=node("button",undo?"link":"secondary",text);
     b.type="button";b.id=id;b.onclick=()=>setBundle(undo);tools.append(b);
    }
    grid.append(tools);
   }
   for(const [name,title,titleEn,hint,hintEn,values=toggles] of items){
    const row=node("div","form-row"),caption=node("label","",label(title,titleEn)),sel=node("select");
    sel.id="device-"+name;caption.htmlFor=sel.id;
    caption.append(node("small","",label(hint,hintEn)));
    sel.add(new Option(label("默认","Default"),""));
    for(const [value,cn,us] of values)sel.add(new Option(label(cn,us),value));
    sel.value=choices()[name]||"";
    sel.onchange=()=>{
     if(sel.value)choices()[name]=sel.value;
     else delete choices()[name];
     store();
    };
    row.append(caption,sel);grid.append(row);
   }
   details.append(summary,grid);panel.append(details);
  }
  root.replaceChildren(panel);root.dataset.language=language;
  update();
 }
 document.addEventListener("change",e=>{
  if(e.target.id==="input-mode"||e.target.id==="upscaler")update();
 });
 function reload(){
  saved=null;previous=undefined;
  $("device-options").replaceChildren();
  render();
 }
 return {read,render,update,reload};
})();
function renderDeviceOptions(){deviceOptionsUI.render();}
function readDeviceOptions(){return deviceOptionsUI.read();}
