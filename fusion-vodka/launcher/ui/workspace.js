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
 add(tr("导出运行日志"),"Biggoose","log",exportLog,"日志 反馈 导出 log export");
 add(tr("数据迁移"),tr("缓存与存档"),"folder",()=>show("transfer"),"import saves pipeline render 导入 渲染管线 存档 备份");
 add(tr("修改器"),"WorldSmith","pad",()=>show("trainer"),"trainer mods F4 模组");
 if(state.adapter?.nvidia)add(tr("NVIDIA 着色器堆"),group,"chip",()=>{show("setup");$("heap-row").scrollIntoView({block:"center"});},"shader cache 2048 着色器缓存 显存");
 add(tr("恢复上次画面设置"),group,"history",restoreGraphics,"recover backup rollback 还原 回退");
 for(const id of [...Object.keys(fields),"dlss-addon","prefetch","input-mode","workers","overlay","ghost","fsr-version"]){
  if(id==="reflex"&&!state.adapter?.nvidia)continue;
  const alias=({upscaler:"DLSS FSR XeSS TAAU 关闭 off", "dlss-addon":"MFG INT8 3060 DLSS 帧生成", generator:"DLSS FSR XeSS MVFG Streamline 后端",generation:"生成倍数 2x 6x multiplier",stream:"vram 显存",distance:"LOD 视距",prefetch:"PSO 卡顿 pipeline 管线",overlay:"FPS F9 帧率",base:"FPS cap 限帧",texture:"mip 显存",resolution:"1080p 4K", "quad-wait":"阴影 闪块 flicker", "input-mode":"controller SDL HID 手柄"})[id]||"";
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
function syncWorkspace(){
 const count=Object.keys(changes()).length;
 $("saved-state").textContent=graphicsWrite?localText("保存中…","Saving…"):localText("自动保存","Auto-save");
 $("saved-state").classList.toggle("writing",!!graphicsWrite);
 $("collapse").disabled=working;
 advancedEditor.syncMode();
 $("restore-settings").disabled=working||!loaded||!native||!!graphicsWrite;
 $("search").disabled=working||!loaded;
 const sr=$("upscaler").value,mode=$("quality").value;
 const effective=mode==="native"&&!allowsNative()?"quality":mode;
 const name=sr==="off"?localText("游戏默认 · TAAU","Game default · TAAU"):displayOption("upscaler",sr)+" "+(effective==="native"?"DLAA":displayOption("quality",effective));
 const summary=[$("resolution").value.replace("x"," × "),name];
 const fg=$("generation").value,backend=activeGenerator($("generator").value,fg);
 const cap=$("base").value;
 if(sr!=="off"&&/^[2-6]x$/.test(fg))summary.push((backend==="default"?"FG":backend==="xess"?"XeSS":backend==="dlss"&&$("dlss-addon").value!=="stock"?($("dlss-addon").value==="mfg"?"DLSS MFG":"DLSS INT8"):backend.toUpperCase())+" "+fg[0]+"×");
 $("render-summary").replaceChildren(...summary.filter(Boolean).map(t=>node("span","",t)));
 if(count)$("target-fps").textContent=localText("基础上限 ","Base cap ")+cap+" FPS   /   "+localText("帧生成 ","FG ")+displayOption("generation",fg);
}
function connectWorkspace(){
 connectSearch();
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
