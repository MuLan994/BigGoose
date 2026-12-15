"use strict";
// Labels refer to the classic button layout. The small INI identifier is useful
// for players with another in-game controller layout or an older custom file.
const bindingGroups=[
 ["移动","Movement",{
  MoveUp:["前进 / 油门","Forward / accelerate"],MoveDown:["后退 / 刹车","Back / brake"],
  MoveLeft:["向左 / 左转","Move / steer left"],MoveRight:["向右 / 右转","Move / steer right"],
  LS:["冲刺","Sprint"],A:["跳跃 / 确认","Jump / confirm"],B:["下蹲 / 返回","Crouch / back"],
  Y:["进入 / 离开载具","Enter / exit vehicle"],Dive:["潜水","Dive"],Sprint:["自动冲刺","Auto sprint"]
 }],
 ["动作","Actions",{
  X:["近战","Melee"],Focus:["专注 / 特殊能力","Focus / special"],RT:["射击 / 右扳机","Fire / right trigger"],
  LT:["瞄准 / 左扳机","Aim / left trigger"],LB:["武器轮盘","Weapon wheel"],RB:["掩体 / 右肩键","Cover / right bumper"],
  QuickThrow:["快速投掷","Quick throw"],SwitchShoulder:["切换肩侧","Switch shoulder"]
 }],
 ["驾驶","Driving",{
  Handbrake:["手刹","Handbrake"],Horn:["鸣笛","Horn"],Headlights:["车灯","Headlights"],VehicleAim:["载具瞄准","Vehicle aim"]
 }],
 ["飞行","Flight",{
  AircraftYawLeft:["飞机左偏航","Yaw left"],AircraftYawRight:["飞机右偏航","Yaw right"],
  AircraftPitchForward:["机头下压","Pitch down"],AircraftPitchBack:["机头上抬","Pitch up"],AircraftGear:["起落架","Landing gear"]
 }],
 ["视角","Camera",{
  View:["切换视角 / 地图","Camera / map"],RS:["向后看","Look behind"],LookUp:["向上看","Look up"],LookDown:["向下看","Look down"],
  LookLeft:["向左看","Look left"],LookRight:["向右看","Look right"],RightStickMouse:["鼠标控制右摇杆","Mouse to right stick"]
 }],
 ["菜单","Menus",{
  Menu:["暂停 / 菜单","Pause / menu"],DpadUp:["方向键上 / 手机","D-pad up / phone"],
  DpadDown:["方向键下","D-pad down"],DpadLeft:["方向键左","D-pad left"],DpadRight:["方向键右 / 互动","D-pad right / interact"]
 }]
];
const bindingLabels=Object.assign({},...bindingGroups.map(g=>g[2]));
const actions=Object.fromEntries(Object.values(bindingLabels).map(([zh,en])=>[en,zh]));
const keyRows=new Map();
let bindingWrite=null,bindingTimeout,bindingLoad=0,bindingError="",bindingStatus="idle",bindingGroup=-1;
let recording=null,resetKeys=false;
function keyText(zh,en){return language==="en"?en:zh;}
// The runtime stores these options and action assignments in one bindings.ini.
// Keep both on the same save queue, even while the panel is collapsed.
const keyPreferences=new Map();
const inputOptions={
 NativeAim:["原生鼠标瞄准","Native mouse aim"],
 AimSensitivity:["瞄准灵敏度","Aim sensitivity", [0.00005,0.05]],
 Sensitivity:["右摇杆模拟灵敏度","Stick look sensitivity",[0.005,5]],
 InvertY:["反转 Y 轴","Invert Y axis"],
 MenuMouse:["菜单与地图光标","Menu & map cursor"],
 Prompts:["按键提示图标","Button prompts",{auto:["自动","Auto"],keys:["键鼠","Keys"],xbox:["Xbox","Xbox"],playstation:["PlayStation","PlayStation"]}],
 NativeActions:["原生键鼠动作","Native actions"],
 WheelWeaponSwitch:["滚轮切换武器","Wheel weapon switching"],
 AutoPadLayout:["自动跟随手柄布局","Match controller layout"],
 SprintMode:["冲刺模式","Sprint mode",{tap:["连按 A","Tap A"],holda:["长按 A","Hold A"],click:["按下 LS","Click LS"],hold:["长按 LS","Hold LS"]}],
 KeyboardDriving:["键盘驾驶","Keyboard driving"],
 VehicleAutoCenter:["驾驶视角回正","Vehicle camera centering",{auto:["自动","Auto"],off:["关闭","Off"],on:["游戏原生","Stock"]}]
};
function keyPreferenceLanguage(){
 const panel=$("key-preferences");if(!panel)return;
 const L=keyText;
 $("pref-caption").textContent=L("键鼠偏好","Mouse & keyboard preferences");
 $("pref-note").textContent=L("与按键共用配置文件。按键提示图标在下次启动时生效。","Saved with your bindings. Prompt icons apply on next launch.");
 $("pref-defaults").textContent=L("恢复默认偏好","Reset preferences");
 for(const [name,{input,label}] of keyPreferences){
  const [zh,en,spec]=inputOptions[name];label.textContent=L(zh,en);
  if(Array.isArray(spec)){
   label.append(node("small","",spec.join(" – ")));continue;
  }
  const choices=spec||{0:["关闭","Off"],1:["开启","On"]};
  const previous=input.options.length?input.value:keyData.preferences[name];
  input.replaceChildren();
  if(name==="AutoPadLayout"&&previous===""){
   const inferred=new Option(L("内核判断","Inferred"),"");inferred.disabled=true;input.add(inferred);
  }
  for(const [value,text] of Object.entries(choices))input.add(new Option(L(...text),value));
  input.value=previous;
 }
 syncControls();
}
function drawKeyPreferences(){
 keyPreferences.clear();$("key-preferences")?.remove();
 if(!keyData?.preferences)return;
 const panel=node("details","panel"),header=node("summary"),body=node("div","pref-grid");
 panel.id="key-preferences";const caption=node("strong");caption.id="pref-caption";
 header.append(caption,node("span","",Object.keys(inputOptions).length));
 const actions=node("div","pref-actions"),note=node("small"),reset=node("button","link");
 note.id="pref-note";reset.id="pref-defaults";reset.type="button";
 actions.append(note,reset);panel.append(header,actions,body);
 reset.onclick=()=>{
  for(const [name,{input}] of keyPreferences)input.value=keyData.preferenceDefaults[name];
  syncControls();saveKeys();
 };
 for(const [name,[,,spec]] of Object.entries(inputOptions)){
  const row=node("div","pref-field"),label=node("label"),numeric=Array.isArray(spec),input=node(numeric?"input":"select");
  input.id="pref-"+name;label.htmlFor=input.id;
  if(numeric){
   input.type="number";input.min=spec[0];input.max=spec[1];input.step="any";input.inputMode="decimal";input.required=true;
   input.value=keyData.preferences[name];
   input.oninput=()=>{if(input.validity.valid)scheduleKeys();};
  }
  input.onchange=()=>{
   if(numeric&&!input.validity.valid){
    input.value=keyData.preferences[name];notify(keyText("超出灵敏度范围，已还原。","Sensitivity outside range. Previous value restored."));return;
   }
   saveKeys();
  };
  row.append(label,input);body.append(row);keyPreferences.set(name,{input,label});
 }
 document.querySelector("#keymap .binding-filters").before(panel);
}
function keyChanges(){
 const changes={};
 if(keyData)for(const [name,{input}] of keyRows){
  const v=input.value.trim()||"none";
  if(v!==keyData.keys[name])changes[name]=v;
 }
 if(keyData?.preferences)for(const [name,{input}] of keyPreferences){
  if(input.value!==keyData.preferences[name]&&input.value&&input.validity.valid)changes[name]=input.value;
 }
 return changes;
}
function keyWritePending(){return !!(bindingWrite||resetKeys||Object.keys(keyChanges()).length);}
function keyStatus(){
 const L=keyText,status=$("key-status");
 const custom=keyData?[...keyRows].filter(([name,{input}])=>!isDefaultBinding(name,input.value)).length:0;
 $("key-layout").textContent=custom?L("我的按键 · "+custom+" 项自定义","My bindings · "+custom+" customized"):L("Biggoose 经典键位","Biggoose Classic");
 status.textContent=bindingError||(bindingStatus==="loading"?L("正在读取按键…","Loading bindings…"):
  bindingStatus==="saving"?L("保存中…","Saving…"):
  bindingStatus==="saved"?L("已自动保存","Saved automatically"):
  bindingStatus==="preview"?L("请在桌面启动器中编辑键位。","Open the desktop launcher to edit bindings."):L("修改后自动保存","Changes save automatically"));
 status.dataset.tone=bindingError?"error":bindingStatus;
 $("reload-keys").hidden=!bindingError;
 $("reload-keys").textContent=L("放弃本页改动并重读","Discard and reload");
 $("defaults").disabled=!keyData||bindingStatus==="loading";
}
function isDefaultBinding(name,value){
 const normalized=s=>(s||"none").replace(/\s/g,"").toLowerCase();
 return normalized(value)===normalized(keyData.defaults[name]);
}
function updateBindingRow(name){
 const {row,input,reset,add}=keyRows.get(name);
 const custom=!isDefaultBinding(name,input.value);
 row.classList.toggle("custom",custom);
 reset.disabled=!custom;
 add.disabled=input.value.split(",").length>=4;
 input.classList.toggle("empty",!input.value||input.value==="none");
}
function filterKeys(){
 const q=$("key-filter").value.trim().toLowerCase();
 let count=0;
 for(const group of $("keys").children){
  let matches=0;
  for(const row of group.querySelectorAll(".binding-row")){
   const name=row.dataset.binding,input=keyRows.get(name).input;
   const terms=[name,...bindingLabels[name],input.value].join(" ").toLowerCase();
   row.hidden=!terms.includes(q);
   if(!row.hidden)matches++;
  }
  group.hidden=!matches||(bindingGroup!==-1&&bindingGroup!==Number(group.dataset.group));
  if(!group.hidden)count+=matches;
 }
 $("key-empty").hidden=!keyData||count>0;
 for(const btn of $("key-groups").children)btn.setAttribute("aria-pressed",Number(btn.dataset.group)===bindingGroup?"true":"false");
}
function refreshKeyLanguage(){
 keyPreferenceLanguage();
 const L=keyText;
 $("key-help").textContent=L("点按键框后按键、点击鼠标或滚动滚轮。用 + 添加备用键，Delete 清空，点动作名称可输入键名。","Select a box and press a key, click or scroll. Use + for an alternate, Delete to clear, or click an action to type names.");
 $("key-empty").textContent=L("没有匹配的动作或按键","No matching actions or keys");
 for(const btn of $("key-groups").children){
  const g=bindingGroups[Number(btn.dataset.group)];
  btn.textContent=g?L(g[0],g[1]):L("全部","All");
 }
 for(const group of $("keys").children){
  const g=bindingGroups[Number(group.dataset.group)];
  group.querySelector("h3 span").textContent=L(g[0],g[1]);
  const note=group.querySelector(".flight-hint");
  if(note)note.textContent=L("未单独设置俯仰时，用前进和后退控制机头。","Without a pitch pair, forward and back control pitch.");
 }
 for(const [name,{input,title,add,reset,edit}] of keyRows){
  const label=L(...bindingLabels[name]);
  title.textContent=label;
  input.setAttribute("aria-label",label);
  input.placeholder=L("未绑定","Unbound");
  add.title=L("添加备用键","Add alternate");
  reset.title=L("恢复此项","Reset to")+" · "+keyData.defaults[name];
  edit.title=L("输入键名，多个键用英文逗号分开","Type comma-separated key names");
  for(const button of [add,reset,edit])button.setAttribute("aria-label",label+" · "+button.title);
 }
 keyStatus();filterKeys();
}
function keyToken(e){
 if(/^Numpad\d$/.test(e.code))return "Num"+e.code.slice(-1);
 if(/^Key[A-Z]$/.test(e.code))return e.code.slice(-1);
 if(/^Digit\d$/.test(e.code))return e.code.slice(-1);
 if(/^F(?:[1-9]|1[0-2])$/.test(e.key))return e.key;
 if(/^[a-z0-9]$/i.test(e.key))return e.key.toUpperCase();
 const punctuation={Semicolon:"Semicolon",Equal:"Equals",Comma:"Comma",Minus:"Minus",Period:"Period",Slash:"Slash",Backquote:"Grave",BracketLeft:"LBracket",Backslash:"Backslash",BracketRight:"RBracket",Quote:"Quote"};
 if(punctuation[e.code])return punctuation[e.code];
 if(["Tab","Backspace","Enter","CapsLock","Home","End","Insert","PageUp","PageDown"].includes(e.key))return e.key;
 return ({Control:"Ctrl",Shift:"Shift",Alt:"Alt",Escape:"Esc"," ":"Space",ArrowLeft:"Left",ArrowRight:"Right",ArrowUp:"Up",ArrowDown:"Down"})[e.key];
}
function setKey(name,value){
 const {input}=keyRows.get(name);
 input.value=value==="none"?"":value;
 updateBindingRow(name);saveKeys();
}
function bindRow(name){
 const row=node("div","binding-row"),title=node("strong"),input=node("input"),edit=node("button","binding-name");
 const add=node("button","binding-add","+"),reset=node("button","binding-reset","↶");
 row.dataset.binding=name;
 input.type="text";input.readOnly=true;input.name=name;input.autocomplete="off";input.maxLength=96;input.spellcheck=false;
 input.value=keyData.keys[name]==="none"?"":keyData.keys[name];
 add.hidden=(keyData.single||[]).includes(name);
 edit.append(title,node("small","",name));
 const stop=()=>{
  if(recording?.input!==input)return;
  recording=null;row.classList.remove("recording");input.placeholder=keyText("未绑定","Unbound");
  input.readOnly=true;
 };
 const start=(append=false)=>{
  if(!input.readOnly)return;
  input.focus({preventScroll:true});input.select();
  recording={input,append};row.classList.add("recording");
  input.placeholder=keyText("请按键…","Press a key…");
 };
 const capture=token=>{
  const values=recording?.append&&input.value?input.value.split(",").map(s=>s.trim()):[];
  if(token&&!values.some(v=>v.toLowerCase()===token.toLowerCase()))values.push(token);
  stop();input.blur();setKey(name,token?values.join(", "):"");
 };
 const type=()=>{
  stop();input.readOnly=false;input.focus({preventScroll:true});input.select();
 };
 edit.onclick=type;
 add.onclick=()=>start(true);
 reset.onclick=()=>setKey(name,keyData.defaults[name]);
 input.oninput=()=>{updateBindingRow(name);scheduleKeys();};
 input.onblur=()=>{stop();if(!input.readOnly){input.readOnly=true;saveKeys();}};
 input.onmousedown=e=>{
  if(!input.readOnly)return;
  e.preventDefault();
  const button=["Mouse1","Mouse3","Mouse2","Mouse4","Mouse5"][e.button];
  if(!button)return;
  if(recording?.input===input)capture(button);
  else start(false);
 };
 input.oncontextmenu=e=>e.preventDefault();
 input.onwheel=e=>{
  if(recording?.input!==input||!e.deltaY)return;
  e.preventDefault();capture(e.deltaY<0?"WheelUp":"WheelDown");
 };
 input.onkeydown=e=>{
  if(!input.readOnly){
   if(e.key==="Escape"){e.preventDefault();setKey(name,keyData.keys[name]);input.blur();}
   if(e.key==="Enter"){e.preventDefault();input.blur();}
   return;
  }
  if(!recording&&["Tab","Escape"].includes(e.key))return;
  if(e.metaKey||e.isComposing||e.repeat)return;
  if(!recording&&["Enter"," "].includes(e.key)){e.preventDefault();start();return;}
  e.preventDefault();e.stopPropagation();
  if(e.key==="Delete")capture("");
  else{
   const token=keyToken(e);
   if(token)capture(token);
  }
 };
 const line=node("div","binding-field");
 line.append(input,add,reset);row.append(edit,line);
 keyRows.set(name,{row,title,input,edit,add,reset});
 updateBindingRow(name);
 return row;
}
function drawKeys(){
 keyRows.clear();recording=null;
 $("keys").replaceChildren();
 for(const [i,g] of bindingGroups.entries()){
  const group=node("section","binding-group"),head=node("h3"),items=node("div","binding-grid");
  group.dataset.group=i;head.append(node("span"),node("small","",Object.keys(g[2]).length));
  group.append(head,items);
  for(const name of Object.keys(g[2]))if(Object.hasOwn(keyData.keys,name))items.append(bindRow(name));
  if(Object.hasOwn(g[2],"AircraftGear"))group.append(node("p","flight-hint"));
  $("keys").append(group);
 }
 $("key-file").textContent=keyData.path;
 drawKeyPreferences();refreshKeyLanguage();
}
async function keyEditor(discard=false){
 if(!discard&&keyWritePending()&&!(await saveKeys()))return;
 const generation=++bindingLoad;
 clearTimeout(bindingTimeout);
 bindingError="";resetKeys=false;keyData=null;recording=null;keyRows.clear();
 $("keys").replaceChildren();$("key-file").textContent="";$("key-filter").value="";bindingGroup=-1;
 drawKeyPreferences();bindingStatus=native?"loading":"preview";refreshKeyLanguage();
 if(!native)return;
 try{
  const result=await call("bindings");
  if(generation!==bindingLoad)return;
  keyData=result;bindingStatus="idle";drawKeys();
 }catch(e){if(generation===bindingLoad){bindingError=e.message;keyStatus();}}
}
function scheduleKeys(){
 clearTimeout(bindingTimeout);
 bindingStatus="saving";bindingError="";keyStatus();
 bindingTimeout=setTimeout(saveKeys,350);
}
function saveKeys(){
 clearTimeout(bindingTimeout);
 if(bindingWrite)return bindingWrite;
 if(!keyData)return Promise.resolve(true);
 if(!keyWritePending()){bindingStatus="idle";bindingError="";keyStatus();return Promise.resolve(true);}
 const flush=async()=>{
  while(true){
   const changes=keyChanges(),reset=resetKeys;
   if(!reset&&!Object.keys(changes).length)return true;
   resetKeys=false;bindingError="";bindingStatus="saving";keyStatus();
   // Accept normalized responses and dependent defaults without replacing
   // a later keypress while this write was in flight.
   const sentPrefs=new Map([...keyPreferences].map(([k,{input}])=>[k,input.value]));
   const sent=new Map([...keyRows].map(([k,{input}])=>[k,input.value]));
   try{
    keyData=await call("saveBindings",{revision:keyData.revision,path:keyData.path,changes,restore:reset?"yes":"no"});
   }catch(e){resetKeys=resetKeys||reset;throw e;}
   for(const [name,{input}] of keyRows){
    if(input.value!==sent.get(name))continue;
    const value=keyData.keys[name];
    const current=input.value.trim()||"none";
    if(current!==value)input.value=value==="none"?"":value;
    updateBindingRow(name);
   }
   for(const [name,{input}] of keyPreferences){
    if(input.value===sentPrefs.get(name)&&input.value!==keyData.preferences[name])input.value=keyData.preferences[name];
   }
   if(keyPreferences.size)syncControls();
   $("key-file").textContent=keyData.path;bindingStatus="saved";keyStatus();
  }
 };
 bindingWrite=flush().catch(e=>{bindingError=e.message;keyStatus();return false;})
  .finally(()=>{bindingWrite=null;});
 return bindingWrite;
}
function connectKeymap(){
 $("key-filter").oninput=filterKeys;
 $("reload-keys").onclick=()=>keyEditor(true);
 $("defaults").onclick=()=>{
  if(!keyData)return;
  for(const [name,{input}] of keyRows){
   const value=keyData.defaults[name];
   input.value=value==="none"?"":value;updateBindingRow(name);
  }
  resetKeys=true;saveKeys();filterKeys();
 };
 for(let i=-1;i<bindingGroups.length;i++){
  const tab=node("button");
  tab.dataset.group=i;
  tab.onclick=()=>{bindingGroup=i;filterKeys();};
  $("key-groups").append(tab);
 }
 refreshKeyLanguage();
}
