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
   ["asyncCompute","主机异步计算队列","Host async compute queue","驱动不稳定时可尝试关闭","Try disabling if the driver is unstable"],
   ["dlssPreset","DLSS 模型预设","DLSS model preset","仅用于 DLSS 超分，内核默认为 K","DLSS upscaling only. Runtime default is K.",
    ["M","L","K","J","E","D","C","B","A"].map(v=>[v,v])],
   ["mipBias","纹理采样偏移","Sampler mip bias","与游戏内偏移叠加。值越低，闪烁风险越高","Adds to in-game bias. Lower values may shimmer.",
    [["auto","按缩放自动","Auto by scale"],["auto-soft","柔和自动","Auto soft"],
     ...["-2","-1.5","-1","-0.75","-0.5","-0.25","0","0.25","0.5","0.75","1","1.5","2"].map(v=>[v,Number(v)>0?"+"+v:v])]],
   ["gpuCrashDiagnostics","显卡崩溃诊断","GPU crash details","详细模式可能降低性能","Full diagnostics may reduce performance",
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
  if(name==="allowTearing")return choices().vsync==="on";
  if(name==="dlssPreset")return state.adapter?.nvidia===false||["fsr","xess","off"].includes($("upscaler")?.value);
  if(["dsTriggers","dsTriggerStrength","dsLightbar"].includes(name)&&$("input-mode")?.value==="sdl")return true;
  return name==="dsTriggerStrength"&&choices().dsTriggers==="off";
 }
 function read(){
  return Object.fromEntries(Object.entries(choices()).filter(([name])=>!inactive(name)));
 }
 function update(){
  const root=$("device-options");
  if(!root?.firstChild)return;
  for(const [name] of fields){
   const sel=$("device-"+name);
   sel.disabled=inactive(name);
   sel.closest(".form-row").classList.toggle("device-muted",sel.disabled);
  }
  const count=Object.keys(choices()).length;
  $("device-reset").disabled=!count;
  $("device-status").textContent=count
    ?label("已自定义 "+count+" 项 · 下次启动生效",count+" customized · Next launch")
    :label("默认沿用现有设置","Uses existing settings");
  syncControls();
 }
 function store(){
  try{localStorage.setItem(key(),JSON.stringify(choices()));}
  catch{notify(label("无法保存本机偏好，本次窗口内仍可使用。","Storage unavailable. Changes apply to this window only."));}
  update();
 }
 function render(){
  const root=$("device-options");
  if(!root)return;
  if(root.firstChild&&root.dataset.language===language){update();return;}
  const expanded=[...root.querySelectorAll("details")].map(d=>d.open);
  const panel=node("section","panel integration");
  const header=node("div","card-head"),status=node("small"),reset=node("button","link",label("恢复默认","Reset"));
  reset.type="button";reset.id="device-reset";status.id="device-status";
  reset.onclick=()=>{
   saved={};
   for(const sel of root.querySelectorAll("select"))sel.value="";
   store();
  };
  header.append(node("h3","",label("启动与设备","Launch and devices")),status,reset);
  panel.append(header);
  for(const [index,[zh,en,items]] of groups.entries()){
   const details=node("details"),summary=node("summary"),grid=node("div","fields");
   details.open=expanded[index]??false;
   summary.append(node("strong","",label(zh,en)),node("span","",String(items.length)));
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
 return {read,render};
})();
function renderDeviceOptions(){deviceOptionsUI.render();}
function readDeviceOptions(){return deviceOptionsUI.read();}
