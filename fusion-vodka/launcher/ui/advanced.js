"use strict";
// settings.ini is also written by F10. Only send edited keys and the revision
// received on opening this section. Never rebase a failed write automatically.
const advancedEditor=(()=>{
 const groups={
  display:["显示与面板","Display & overlay"],render:["图像重建与延迟","Reconstruction & latency"],
  camera:["镜头与特效","Camera & effects"],world:["世界与人群","World & population"],
  sticks:["手柄摇杆","Controller sticks"],
  effects:["渲染与特效","Rendering & effects"],lighting:["光照与阴影","Lighting & shadows"],
  objects:["角色、物体与载具","Characters, objects & vehicles"],textures:["纹理与细节距离","Textures & detail distance"],
  water:["水体与反射","Water & reflections"]
 };
 const labels={default:["默认","Default"],on:["开启","On"],off:["关闭","Off"],borderless:["无边框","Borderless"],
  auto:["自动","Auto"],always:["常显","Always"],linear:["线性","Linear"],quadratic:["二次曲线","Quadratic"],
  windowed:["窗口","Windowed"],low:["低","Low"],medium:["中","Medium"],high:["高","High"],ultra:["极高","Ultra"]};
 const errors={
  TITLE:["未识别游戏编号，请先核验游戏目录。","Game ID not found. Verify the game folder first."],
  BUSY:["游戏运行中，请退出后重新读取。","Game running. Exit the game and reload."],
  STALE:["文件已由其他程序修改。重新读取会丢弃未保存的更改。","File changed externally. Reloading discards unsaved edits."],
  LINK:["设置路径是链接，无法安全写入。","The settings path contains a link."],
  SIZE:["设置文件过大，未写入。","Settings file too large. No changes written."],
  ENCODING:["请使用 UTF-8 设置文件。","Use a UTF-8 settings file."]
 };
 const tr=(zh,en)=>language==="en"?en:zh;
 const button=(cls,text,run)=>{const b=node("button",cls,text);b.type="button";b.onclick=run;return b;};
 let data=null,draft={},error="",saving=null,reading=0,filter="",onlyChanged=false;
 const expanded=new Set(),rows=new Map();
 function current(key){return draft[key]??data.values[key]??"default";}
 function syncMode(){
  const box=$("fullscreen");
  // The runtime treats a missing/default display_mode as borderless.
  box.indeterminate=!data;box.checked=!!data&&current("display_mode")!=="windowed";
  box.disabled=!data||data.locked||state.busy||working||!loaded||!!error;
  box.parentElement.title=error?errorText():data?.locked||state.busy?tr("游戏中按 Alt+Enter 临时切换，或按 F10 修改窗口模式","Use Alt+Enter to toggle or F10 to save the window mode"):
   tr("勾选使用无边框全屏，取消后以窗口启动。游戏中按 Alt+Enter 切换。","Checked for borderless fullscreen, unchecked for windowed. Alt+Enter toggles in game.");
 }
 function change(key,value){
  if(!data||data.locked)return;
  ++reading; // Ignore a reload dispatched before this edit.
  draft[key]=value;
  if(key==="display_mode"){
   const field=$("adv-display_mode");if(field)field.value=value;
   syncMode();
  }
  filterGroups();if(!error)flush();
 }
 function dirty(){return !!saving||!!Object.keys(draft).length;}
 function failure(e){error=e.message||"ERROR";}
 function errorText(){return tr(...(errors[error]||["设置文件读写失败，请检查文件权限后重试。","Unable to access settings.ini. Check permissions and retry."]));}
 async function save(){
  try{
   while(Object.keys(draft).length){
    const changes={...draft};
    const result=await call("saveAdvanced",{revision:data.revision,changes});
    data.values=result.values;data.revision=result.revision;
    for(const [k,v] of Object.entries(changes))if(draft[k]===v)delete draft[k];
   }
   return true;
  }catch(e){failure(e);notify(errorText());return false;}
  finally{saving=null;status();}
 }
 async function flush(){
  if(saving)return saving;
  if(!dirty())return true;
  if(error){notify(errorText());return false;}
  saving=save();status();return saving;
 }
 function status(){
  syncMode();
  const out=$("adv-status");if(!out)return;
  out.classList.toggle("adv-error",!!error);
  out.textContent=error?errorText():data.locked?tr("游戏运行中 · 只读","Game running · Read only"):
   saving?tr("正在保存…","Saving…"):tr("自动保存 · 下次启动生效","Auto-save · Next launch");
  $("adv-refresh").disabled=!!saving;
  $("adv-retry").hidden=!error||!dirty()||error==="STALE";
 }
 function makeControl(def){
  const id="adv-"+def.key, title=tr(def.zh,def.en);
  const row=node("div","adv-row"),label=node("label","",title);label.htmlFor=id;
  const hint=node("small","",tr(def.hintZh,def.hint));hint.id=id+"-hint";label.append(hint);
  const sel=node("select");sel.id=id;sel.setAttribute("aria-describedby",hint.id);
  if(def.key.startsWith("hdr_")||def.key.endsWith("_stick_sensitivity"))sel.dataset.ordered="true";
  sel.title=def.key;sel.disabled=data.locked;
  for(const value of ["default",...def.choices]){
   const text=labels[value]?tr(...labels[value]):value.toUpperCase();
   sel.add(new Option(text,value));
  }
  sel.value=current(def.key);
  sel.onchange=()=>change(def.key,sel.value);
  row.classList.toggle("adv-set",sel.value!=="default");
  row.append(label,sel);return row;
 }
 function availability(){
  renderMemoryFit();
  if(typeof addons!=="undefined")addons.render();
  if(!data)return;
  const sr=$("upscaler").value,rate=$("generation").value,fg=activeGenerator($("generator").value,rate);
  const gpu=state.adapter,lib=state.components,rtx=gpu?.upscaler==="dlss";
  const nrReason=typeof addons!=="undefined"?addons.reason():tr("请检查 DLSS 5 组件。","Check DLSS 5 components.");
  const reason={
   frame_warp:(!rtx||!lib.warp?.ready||sr==="off"||(/^[2-6]x$/.test(rate)&&fg!=="dlss"))&&tr("需 RTX、超分及 Frame Warp 组件。请关闭插帧或改用 DLSS 插帧。","Requires RTX, an upscaler and Frame Warp. Use DLSS FG or turn generation off."),
   ray_reconstruction:(!rtx||!lib.rr?.ready||sr!=="dlss")&&tr("需 RTX、DLSS 超分和光线重建组件。","Requires RTX, DLSS upscaling and Ray Reconstruction."),
   neural_rendering:nrReason,
   upscaler_sharpener:(sr!=="dlss"||!Number($("sharpening").value))&&tr("仅用于已开启锐化的 DLSS。","Enable sharpening with DLSS first.")
  };
  reason.frame_warp_reach=reason.frame_warp||current("frame_warp")!=="on"&&tr("需先开启帧变换。","Enable Frame Warp first.");
  reason.neural_rendering_scale=reason.neural_rendering||current("neural_rendering")!=="on"&&tr("需先开启神经渲染。","Enable Neural Rendering first.");
  for(const [k,why] of Object.entries(reason)){
   const el=$("adv-"+k);if(!el)continue;
   const hint=$(el.id+"-hint");
   if(!hint.dataset.original)hint.dataset.original=hint.textContent;
   hint.textContent=why||hint.dataset.original;
   for(const o of el.options)o.disabled=!!why&&o.value!=="off"&&o.value!=="default";
  }
 }
 function filterGroups(){
  const query=filter.trim().toLowerCase(),changed=data.definitions.filter(d=>current(d.key)!=="default").length;
  $("adv-changed").textContent=tr("已更改","Changed")+" · "+changed;
  $("adv-changed").setAttribute("aria-pressed",String(onlyChanged));
  let visible=0,experimental=0,mounted=false;
  for(const [id,item] of rows){
   const {details,defs,body,count}=item;
   const hits=defs.filter(d=>(!onlyChanged||current(d.key)!=="default")&&
    (!query||[d.key,d.zh,d.en].some(v=>v.toLowerCase().includes(query))));
   details.hidden=!hits.length;
   visible+=hits.length;if(defs[0].experimental)experimental+=hits.length;
   count.textContent=String(hits.length);
   if(!hits.length)continue;
   const auto=!!query||onlyChanged;
   details.open=auto||expanded.has(id);
   if(!details.open)continue;
   if(!item.controls){
    item.controls=defs.map(makeControl);body.append(...item.controls);mounted=true;
   }
   for(const [i,def] of defs.entries()){
    const row=item.controls[i];row.hidden=!hits.includes(def);
    row.classList.toggle("adv-set",current(def.key)!=="default");
   }
  }
  if($("adv-experimental"))$("adv-experimental").hidden=!experimental;
  $("adv-empty").hidden=!!visible;
  availability();
  if(mounted||rows.get("render")?.controls)syncControls();
 }
 function render(){
  syncMode();
  const el=$("advanced");if(!el)return;
  rows.clear();const box=node("section","panel adv-panel");
  const top=node("div","adv-head"),title=node("h3","",tr("游戏高级设置","Advanced game settings"));
  const refresh=button("link",tr("重新读取","Reload"),()=>load(true));refresh.id="adv-refresh";
  const retry=button("link",tr("重试","Retry"),()=>{error="";flush();});retry.id="adv-retry";retry.hidden=true;
  const state=node("small");state.id="adv-status";state.role="status";
  top.append(title,state,retry,refresh);box.append(top);el.replaceChildren(box);
  if(!data){
   state.textContent=!native?tr("请用 Biggoose.exe 打开","Open Biggoose.exe"):error?errorText():tr("读取中…","Loading…");
   state.classList.toggle("adv-error",!!error);refresh.hidden=!native;return;
  }
  const search=node("input");search.type="search";search.placeholder=tr("搜索选项或配置键","Search settings or keys");
  search.id="adv-search";search.setAttribute("aria-label",search.placeholder);
  search.value=filter;search.oninput=()=>{filter=search.value;filterGroups();};
  const changed=button("secondary","",()=>{onlyChanged=!onlyChanged;filterGroups();});changed.id="adv-changed";
  const tools=node("div","adv-tools");tools.append(search,changed);box.append(tools);
  const notice=node("p","adv-note",tr("实验选项 · 效果未经验证，建议一次只改一项。选择默认可取消覆盖。","Experimental · Effects unverified. Change one setting at a time. Default removes the override."));
  notice.id="adv-experimental";
  for(const [id,label] of Object.entries(groups)){
   const defs=data.definitions.filter(d=>d.group===id);if(!defs.length)continue;
   if(defs[0].experimental&&!notice.parentNode)box.append(notice);
   const details=node("details","adv-group"),head=node("summary"),body=node("div","adv-body"),count=node("span","adv-count");
   details.id="adv-group-"+id;head.append(node("strong","",tr(...label)),count);
   if(defs[0].experimental)head.append(node("small","",tr("实验","Experimental")));
   details.append(head,body);box.append(details);
   head.onclick=e=>{
    e.preventDefault();
    if(onlyChanged||filter.trim()){details.open=!details.open;return;}
    if(expanded.has(id))expanded.delete(id);else expanded.add(id);
    filterGroups();
   };
   rows.set(id,{details,defs,body,count});
  }
  const empty=node("div","adv-empty",tr("没有匹配的选项","No matching settings"));empty.id="adv-empty";box.append(empty);
  filterGroups();status();
 }
 async function load(discard=false){
  if(!$("advanced"))return;
  if(saving)await saving;
  if(!discard&&dirty()){render();return;}
  const token=++reading;
  if(!native){render();return;}
  if(!data)render();
  try{
   const next=await call("advanced");
   if(token!==reading||saving||(!discard&&dirty()))return;
   data=next;draft={};error="";
  }catch(e){
   if(token!==reading)return;
   failure(e);if(!dirty())data=null;
  }
  render();
 }
 async function setNR(on){
  if(!data)await load();
  if(!data||data.locked||error||!await flush())return false;
  const value=on?"on":"off";
  if(current("neural_rendering")!==value)change("neural_rendering",value);
  const ok=await flush();
  render();
  return ok&&current("neural_rendering")===value;
 }
 return {load,render,flush,dirty,availability,syncMode,setNR,setting:key=>data?current(key):"default",setFullscreen:on=>change("display_mode",on?"borderless":"windowed")};
})();
function loadAdvanced(){return advancedEditor.load();}
function refreshAdvancedLanguage(){if($("adv-status"))advancedEditor.render();}
function advancedWritePending(){return advancedEditor.dirty();}
function flushAdvanced(){return advancedEditor.flush();}
