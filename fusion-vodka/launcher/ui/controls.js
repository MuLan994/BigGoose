"use strict";
// The native select remains the source of values and change events.
const tracks=new WeakMap();
// Only ordered values use a slider. Leave hardware, aspect ratios and
// other non-ordinal choices in their existing pickers.
const rangeOrder={
 quality:["ultra performance","performance","balanced","quality","ultra quality","native"],
 sharpening:Array.from({length:11},(_,i)=>String(i/10)),
 base:["20","30","40","60"],distance:["0.6","0.75","0.85","1"],
 texture:["2 levels down","1 level down","full"],stream:["30","35","40","45","50"],
 generation:["default","off","2x","3x","4x","5x","6x"],
 ghost:["0","25","50","75","100"],workers:["auto","5","6","7","8"]
};
function syncRange(sel,opts,group){
 const order=sel.dataset?.ordered==="true"?opts.map(o=>o.value):rangeOrder[sel.id];
 if(!order||opts.length<2||opts.some(o=>!order.includes(o.value)))return false;
 const choices=order.map(v=>opts.find(o=>o.value===v)).filter(o=>o&&!o.disabled);
 if(choices.length<2)return false;
 if(!group?.classList.contains("step-range")){
  group?.remove();
  group=node("div","step-range");
  const input=node("input"),out=node("output"),rail=node("div","step-rail");
  // Let the native thumb follow every pointer position. Only the readout
  // and committed select use discrete settings.
  input.type="range";input.min=0;input.step="any";input.id=sel.id+"-range";
  input.setAttribute("aria-label",settingName(sel.id));
  out.setAttribute("for",input.id);out.setAttribute("aria-hidden","true");
  const stops=node("div","stops");stops.setAttribute("aria-hidden","true");
  rail.append(stops,input);group.append(rail,out);sel.after(group);tracks.set(sel,group);
  // The label targets the keyboard-accessible input, with the select
  // retaining its original id for the native config and translation layers.
  const label=sel.labels?.[0];
  if(label){label.id=sel.id+"-label";input.setAttribute("aria-labelledby",label.id);}
  const nearest=()=>{
   const value=input.valueAsNumber;
   let index=Math.round(value);
   if(!group.choices[index]?.disabled)return index;
   let distance=Infinity;
   group.choices.forEach((option,i)=>{
    if(!option.disabled&&Math.abs(value-i)<distance){index=i;distance=Math.abs(value-i);}
   });
   return index;
  };
  input.oninput=()=>{group.dragging=true;group.paint();};
  input.onchange=()=>{
   const index=nearest(),opt=group.choices[index];
   group.dragging=false;
   input.value=index;group.paint();
   if(!sel.disabled&&opt&&!opt.disabled&&sel.value!==opt.value){
    sel.value=opt.value;sel.dispatchEvent(new Event("change",{bubbles:true}));
   }
  };
  // Returning exactly to the initial value suppresses the native change
  // event. Release the preview in that case too, so refreshes can resume.
  input.onpointerup=()=>{group.dragging=false;};
  input.onkeydown=e=>{
   // With step=any the browser would change the value by 1% per key.
   const dir={ArrowLeft:-1,ArrowDown:-1,PageDown:-1,ArrowRight:1,ArrowUp:1,PageUp:1,Home:1,End:-1}[e.key];
   if(!dir||e.altKey||e.ctrlKey||e.metaKey||input.disabled)return;
   e.preventDefault();
   const count=group.choices.length;
   let i=e.key==="Home"?-1:e.key==="End"?count:nearest();
   for(i+=dir;i>=0&&i<count;i+=dir){
    if(!group.choices[i].disabled){input.value=i;input.onchange();break;}
   }
  };
  input.onpointercancel=()=>{
   group.dragging=false;
   input.value=group.choices.findIndex(o=>o.value===sel.value);
   group.paint();
  };
  input.onblur=()=>{if(group.dragging)input.onchange();};
  group.paint=()=>{
   const text=group.labels[nearest()];
   if(sel.id==="quality")paintInput(group.choices[nearest()]?.value);
   if(text==null)return;
   rail.style.setProperty("--fraction",String(+input.value/+input.max));
   const last=Math.floor(input.valueAsNumber);
   if(stops.last!==last){[...stops.children].forEach((dot,i)=>dot.classList.toggle("past",i<=last));stops.last=last;}
   if(out.textContent!==text){
    out.textContent=text;out.title=text;
    input.setAttribute("aria-valuetext",text);
   }
  };
 }
 sel.hidden=true;
 const input=group.querySelector("input");
 // fillForm can recreate every option during a refresh. A new DOM node
 // for the same setting does not invalidate the pointer's live position.
 const same=group.choices?.length===choices.length&&choices.every((o,i)=>o.value===group.choices[i].value);
 if(!same){
  const stops=group.querySelector(".stops");stops.last=-1;stops.replaceChildren(...choices.map(()=>node("i")));
 }
 if(!same||sel.disabled)group.dragging=false;
 group.choices=choices;
 if(group.dragging)return true;
 input.disabled=sel.disabled;input.max=choices.length-1;
 input.setAttribute("aria-label",settingName(sel.id));
 input.value=choices.findIndex(o=>o.value===sel.value||(sel.id==="quality"&&sel.value==="native"&&!allowsNative()&&o.value==="quality"));
 group.labels=choices.map(o=>tr(o.textContent));
 const out=group.querySelector("output"),labels=group.labels.join("\n");
 if(out.dataset.labels!==labels)out.dataset.labels=labels;
 group.paint();
 return true;
}
function syncControls(){
 // A time-ordered history stays a dropdown even with two snapshots.
 for(const sel of document.querySelectorAll("select:not([data-dropdown])")){
  const choices=Array.from(sel.options);
  let group=tracks.get(sel);
  if(syncRange(sel,choices,group))continue;
  if(group?.classList.contains("step-range")){group.remove();tracks.delete(sel);group=null;}
  if(choices.length>4||choices.length<2){
   if(group){group.remove();tracks.delete(sel);}
   sel.hidden=false;continue;
  }
  sel.hidden=true;
  if(!group){
   group=node("div","segments");
   group.role="radiogroup";
   const label=sel.labels?.[0];
   if(label){label.id=label.id||sel.id+"-label";group.setAttribute("aria-labelledby",label.id);}
   else group.setAttribute("aria-label",sel.getAttribute("aria-label")||sel.id);
   sel.after(group);tracks.set(sel,group);
  }
  if(group.source!==choices[0]||group.children.length!==choices.length){
   group.source=choices[0];group.replaceChildren();
   group.style.setProperty("--items",choices.length);
   for(const [i,opt] of choices.entries()){
    const button=node("button","",opt.textContent);
    button.type="button";button.role="radio";
    button.onclick=()=>{
     if(sel.disabled||opt.disabled||sel.selectedIndex===i)return;
     sel.selectedIndex=i;sel.dispatchEvent(new Event("change",{bubbles:true}));
     syncControls();
    };
    button.onkeydown=e=>{
     const dir={ArrowLeft:-1,ArrowRight:1,ArrowUp:-1,ArrowDown:1,Home:1,End:-1}[e.key];
     if(!dir)return;
     e.preventDefault();
     let start=e.key==="Home"?-1:e.key==="End"?choices.length:i;
     for(let j=1;j<=choices.length;j++){
      const target=group.children[(start+dir*j+choices.length)%choices.length];
      if(!target.disabled){target.click();target.focus();break;}
     }
    };
    group.append(button);
   }
  }
  group.style.setProperty("--pos",Math.max(sel.selectedIndex,0));
  const focusIndex=sel.selectedOptions[0]?.disabled?choices.findIndex(o=>!o.disabled):sel.selectedIndex;
  for(const [i,b] of [...group.children].entries()){
   b.disabled=sel.disabled||choices[i].disabled;b.title=choices[i].title;
   b.tabIndex=i===focusIndex?0:-1;
   b.setAttribute("aria-checked",String(i===sel.selectedIndex));
  }
 }
}

const seriesSNative=new Set(["1280x720","1280x800","1664x936","1680x1050","1920x1080","1920x1200","2560x1440"]);
function allowsNative(){
 return $("console-model").value==="series-x"||($("upscaler").value==="dlss"&&seriesSNative.has($("resolution").value));
}
function pictureSize(sr,mode,output){
 const scale={native:1,"ultra quality":.77,quality:2/3,balanced:.58,performance:.5,"ultra performance":1/3}[mode];
 if(!scale||sr==="off"||!/^\d+x\d+$/.test(output))return "";
 const unit=sr==="dlss"&&mode==="native"?1:16;
 return output.split("x").map(n=>unit*Math.min(Math.floor(+n/unit),Math.max(1,Math.round(+n*Math.fround(scale)/unit)))).join(" × ");
}
function normalizePicture(){
 const sr=$("upscaler").value;
 if(sr==="off")$("generation").value="off";
 else if(!allowsNative()&&$("quality").value==="native")$("quality").value="quality";
}
function paintInput(mode){
 const sr=$("upscaler").value,size=pictureSize(sr,mode,$("resolution").value);
 $("scale-preview").textContent=size?"≈ "+size:"";
 $("scale-preview").title=localText("预计内部渲染尺寸，实际尺寸见 F9","Estimated input size. Check F9 for the actual size.");
}
function updatePicture(){
 const sr=$("upscaler").value,off=sr==="off",gpu=state.adapter,addon=$("dlss-addon"),libs=state.components;
 for(const opt of $("upscaler").options){
  const key=opt.value==="xess"?"xessSR":opt.value;
  const incompatible=key==="dlss"&&gpu?.dlssUnavailable;
  opt.disabled=!!(incompatible||native&&loaded&&libs[key]&&!libs[key].ready);
  opt.title=incompatible?tr("当前显卡不支持 DLSS。"):opt.disabled?localText("缺少超分组件","Missing upscaler files"):"";
 }
 const allowed=allowsNative(),q=$("quality");
 const nativeOption=Array.from(q.options).find(o=>o.value==="native");
 if(nativeOption)nativeOption.disabled=!allowed;
 $("graphics").classList.toggle("taau",off);
 $("taau").hidden=!off;
 $("taau").textContent=localText("游戏默认 · TAAU","Game default · TAAU");
 $("sr-note").textContent=off?localText("使用游戏自带 TAAU，帧生成关闭","Built-in TAAU with frame generation off"):localText("超分和帧生成器可以单独选择","Upscaling and frame generation can use different providers");
 $("quality-note").textContent=off?localText("内部尺寸由游戏控制","Internal size is set by the game"):
  !allowed?localText("Series S 原生档仅限指定分辨率的 DLSS","Native requires DLSS at a supported Series S output"):
  sr==="dlss"?localText("原生使用 DLAA，取决于显存条件","Native uses DLAA if memory permits"):
  localText("原生档使用 100% 渲染比例","Native uses a 100% render scale");
 $("sharp-row").hidden=off||sr==="xess"||!originalValues.sharpening;
 for(const id of ["quality","generator","generation","dlss-addon"])if(off)$(id).disabled=true;
 const canMfg=!!(gpu?.mfgCompatible&&libs.mfg?.ready&&libs.streamline?.ready),canInt8=!!(gpu?.int8Compatible&&libs.int8?.ready);
 $("extension-row").hidden=!(canMfg||canInt8);
 for(const opt of addon.options)opt.disabled=opt.value==="stock"?false:opt.value==="mfg"?!canMfg:!canInt8;
 if(addon.selectedOptions[0]?.disabled)addon.value="stock";
 $("addon-link").hidden=off||!(canMfg||canInt8);
 $("addon-note").textContent=addon.value==="stock"?localText("可选第三方组件，默认关闭","Optional third-party modules, off by default"):addon.value==="mfg"?localText("未签名 · 仅在选择 DLSS 插帧时加载","Unsigned · only loaded for DLSS frame generation"):localText("含自签名组件，与 MFG 互斥","Includes self-signed modules. Replaces MFG.");
}
function dlssLimit(){
 const gpu=state.adapter,mode=$("dlss-addon").value;
 if(mode==="mfg"&&gpu?.mfgCompatible&&state.components.mfg?.ready)return 4;
 if(mode!=="stock"&&mode!=="mfg"&&gpu?.int8Compatible&&state.components.int8?.ready)return 4;
 return gpu?.dlssMultiplier||0;
}
function automaticGenerator(n){
 return ["dlss","fsr","xess","mvfg"].find(key=>maxGeneration(key)>=n);
}
function maxGeneration(backend){
 if(backend==="default")return 6;
 if(backend==="goosefg")return 2;
 if(backend==="dlss"&&state.adapter?.dlssUnavailable)return 0;
 if(backend==="mvfg"||!native)return backend==="fsr"?2:backend==="xess"?4:6;
 if(backend==="dlss")return state.components.streamline?.ready?dlssLimit():0;
 if(backend==="xess")return state.components.xess?.ready?state.adapter?.xessMultiplier||2:0;
 return backend==="fsr"&&state.components.fg?.ready?2:0;
}
function setRates(requested,restore=false){
 const generator=$("generator"),backend=generator.value,sel=$("generation"),max=maxGeneration(backend);
 const dlssUnsupported=native&&dlssLimit()<2;
 for(const o of generator.options){
  o.disabled=!maxGeneration(o.value);
  o.textContent=o.disabled?o.value==="dlss"&&dlssUnsupported?state.adapter?.mfgCompatible?localText("DLSS · 先选择扩展","DLSS · Select an extension"):"DLSS · Streamline (RTX 40 / 50)":o.value.toUpperCase()+" · 组件缺失":fields.generator.values[o.value]||o.value;
 }
 const choices=backend==="default"?{default:"沿用游戏",off:"关闭"}:{off:"关闭"};
 for(let n=2;n<=max;n++)choices[n+"x"]=n+"×";
 if(backend==="goosefg")requested=/^[2-6]x$/.test(requested)?"2x":"off";
 if(restore&&requested&&!(requested in choices))choices[requested]=requested==="default"?"沿用游戏":requested.replace("x","×");
 const next=Object.hasOwn(choices,requested)?requested:backend==="default"?"default":requested==="default"||!max?"off":"2x";
 sel.replaceChildren(...Object.entries(choices).map(([key,label])=>new Option(label,key)));
 sel.value=next;
 $("generator-help").textContent=backend==="goosefg"?"内置帧生成器，无需额外下载":dlssUnsupported&&state.adapter?.mfgCompatible?localText("DLSS 插帧需要第三方扩展","DLSS FG requires an extension"):dlssUnsupported?localText("此显卡可选其他帧生成器","Select another frame generator"):"与超分方式独立选择";
}
function activeGenerator(gen,rate){
 return gen==="default"&&/^[2-6]x$/.test(rate)?automaticGenerator(Number(rate[0])):gen;
}
function generatorName(backend){
 return backend==="goosefg"?"GooseFG":backend==="xess"?"XeSS":backend.toUpperCase();
}
function generationValue(){
 const mode=value("frame.generation")||"default",backend=activeGenerator(value("frame.generator")||"default",mode);
 if(mode==="off")return "关闭";
 if(mode==="default")return "沿用游戏";
 return (backend==="default"?"":generatorName(backend)+" ")+mode.replace("x","×");
}
function generationValid(){
 const gen=$("generator").value,rate=$("generation").value;
 if(gen==="goosefg")return rate==="off"||rate==="2x"&&$("upscaler").value!=="off";
 if($("upscaler").value==="off")return rate==="default"||rate==="off";
 return rate==="off"||rate==="default"||gen==="default"||Number(rate[0])<=maxGeneration(gen);
}
// Series S and Series X. Cost model adapted from Vodka v0.7.6
// launcher/src/budget.ts, in hundredths of a GiB. Rates above 4x extend
// the 0.15 step and are estimates. DXGI reports a budget for this process,
// not a forecast of the game's allocations, so keep the conservative cap.
function graphicsFit(p){
 const match=/^(\d+)x(\d+)$/.exec(p.resolution);
 if(!match||+match[1]>65535||+match[2]>65535||!+match[1]||!+match[2]||
    !Number.isFinite(p.total)||p.total<2)return null;
 const pixels=Number(match[1])*Number(match[2]);
 const output=pixels<=3686400?Math.round(Math.max(0,pixels-2073600)*50/1612800):
     50+Math.round((pixels-3686400)*60/4608000);
 const limit=Math.round(p.total*88);
 const dxgi=Number.isFinite(p.budget)&&p.budget>0?Math.round(p.budget*100):0;
 const budget=dxgi>0?Math.min(dxgi,limit):limit;
 const scale=p.sr==="dlss"?({quality:15,"ultra quality":30,native:45}[p.quality]||0):0;
 const rate=p.sr!=="off"&&/^[2-6]x$/.test(p.rate)?Number(p.rate[0]):0;
 const extra=(p.rr?90:0)+(p.nr?80:0)+(p.warp&&(!rate||p.generator==="dlss")?25:0);
 const estimate=(p.model==="series-x"?570:540)+output+extra+scale+(rate?45+(rate-2)*15:0);
 // Do not label a high-resolution interpolated frame as comfortable on
 // smaller Radeons. The model excludes transient, scene-dependent allocations.
 const caution=limitedRadeon({amd:p.amd,gib:p.total})&&pixels>2073600&&rate>0;
 const risk=estimate>=budget?"over":estimate+55>=budget||caution?"tight":"fits";
 return {estimate,budget,dxgi,limit,risk,scale,rate,extra};
}
function fitInputs(){
 const card=state.adapter,lib=state.components;
 const sr=$("upscaler").value,rate=$("generation").value;
 const rtx=card?.upscaler==="dlss"&&sr!=="off";
 const enabled=(key,component)=>rtx&&lib?.[component]?.ready&&advancedEditor.setting(key)==="on";
 return {total:card?.gib,amd:card?.amd,budget:audit?.budgetGiB??card?.budgetGiB,
  sr,rate,model:$("console-model").value,resolution:$("resolution").value,
  quality:$("quality").value==="native"&&!allowsNative()?"quality":$("quality").value,
  rr:sr==="dlss"&&enabled("ray_reconstruction","rr"),
  nr:enabled("neural_rendering",typeof addons!=="undefined"?addons.route():card?.dlssMultiplier===6?"nr":"openNR"),
  generator:activeGenerator($("generator").value,rate),warp:enabled("frame_warp","warp")};
}
function adjustedFit(p,patch){
 const rate=patch.generation||p.rate;
 const generator=activeGenerator($("generator").value,rate);
 return graphicsFit({...p,quality:patch.quality||p.quality,rate,generator});
}
function fitChanges(p,fit){
 // One reversible graphics write. Preserve the resolution, the chosen
 // generator and settings.ini. Never assume that lowering textures saves
 // a fixed amount or that an inherited multiplier is known.
 if(!fit||fit.risk!=="over")return {};
 let best={},lowest=fit.estimate;
 const rates=[null];
 if(fit.rate&&originalValues.generation)
  for(const option of Array.from($("generation").options).reverse())
   if(!option.disabled&&(option.value==="off"||(/^[2-6]x$/.test(option.value)&&Number(option.value[0])<fit.rate)))rates.push(option.value);
 // Keep the highest possible multiplier. At equal rates keep the original
 // image quality whenever it already fits. If nothing fits, show the best
 // reduction and keep the warning visible.
 for(const generation of rates){
  const patch=generation?{generation}:{};
  const options=fit.scale&&originalValues.quality?[patch,{...patch,quality:"balanced"}]:[patch];
  for(const option of options){
   const next=adjustedFit(p,option);
   if(next.risk!=="over")return option;
   if(next.estimate<lowest){best=option;lowest=next.estimate;}
  }
 }
 return best;
}
function renderMemoryFit(){
 const box=$("memory-fit"),check=$("fit-check"),action=$("fit-apply"),note=$("fit-note");
 const p=fitInputs(),fit=graphicsFit(p);
 box.hidden=check.hidden=true;
 if(!fit)return;
 const t=localText,amount=n=>(n/100).toFixed(2);
 box.hidden=false;box.dataset.risk=fit.risk;
 box.style.setProperty("--fill",Math.min(100,fit.estimate*100/fit.budget)+"%");
 const status=fit.risk==="over"?t("超出预算","Over budget"):fit.risk==="tight"?t("余量较小","Tight"):t("有余量","Within budget");
 $("fit-title").textContent=t("显存预估","VRAM estimate")+" · "+status;
 $("fit-summary").textContent=amount(fit.estimate)+" / "+amount(fit.budget)+" GiB";
 const source=fit.dxgi&&fit.dxgi<fit.limit?t("采用核验时的 DXGI 预算","Using the DXGI budget at check time"):t("按专用显存的 88% 估算预算","Budget estimated at 88% of dedicated VRAM");
 const inherited=p.rate==="default"&&p.sr!=="off"?t("未计入游戏自定插帧","Inherited frame generation excluded"):"";
 box.title=[source,inherited,t("实际用量见游戏内 F9","Press F9 in game for actual usage")].filter(Boolean).join(" · ");
 check.hidden=fit.risk==="fits";
 check.textContent=$("fit-title").textContent+" · "+$("fit-summary").textContent;
 const patch=fitChanges(p,fit),labels=[];
 if(patch.quality)labels.push(t("画质调至平衡","Balanced quality"));
 if(patch.generation)labels.push(patch.generation==="off"?t("关闭插帧","Turn off FG"):t("插帧","FG ")+patch.generation[0]+"×");
 action.hidden=!labels.length;
 action.disabled=working||!!graphicsWrite||!!state.busy||checking||!loaded||!generationValid();
 action.textContent=labels.join(" + ")+" →";
 const hints=[inherited];
 if(labels.length){
  const next=adjustedFit(p,patch);
  hints.push(t("调整后约 ","After adjustment ≈ ")+amount(next.estimate)+" GiB"+
   (next.risk==="over"?t("，仍超预算"," (still over budget)"):"")+t("，可从启动台恢复。",". Undo from Home."));
 }
 if(fit.risk==="over"&&!labels.length)
  hints.push(fit.extra?t("可先关闭高开销的高级画面选项。","Try disabling advanced rendering features."):
   t("可尝试降低输出分辨率或纹理细节。","Try a lower output resolution or texture detail."));
 note.textContent=hints.filter(Boolean).join(" · ");note.hidden=!note.textContent;
}
async function applyMemoryFit(){
 if($("fit-apply").disabled||$("fit-apply").hidden||graphicsWrite||working||state.busy)return;
 const p=fitInputs(),patch=fitChanges(p,graphicsFit(p));
 if(!Object.keys(patch).length)return;
 if(patch.quality)$("quality").value=patch.quality;
 if(patch.generation)setRates(patch.generation);
 if(await persistGraphics())notify(localText("已调整，可从启动台恢复上次画面设置。","Applied. Restore the previous graphics settings on Home."));
}
function updateGeneration(){
 const gen=$("generator").value,rate=$("generation").value;
 const invalid=!generationValid(),active=activeGenerator(gen,rate);
 $("ghost-row").hidden=active!=="mvfg"||rate==="off";
 $("reflex-row").hidden=native&&!state.adapter?.nvidia;
 $("fg-help").textContent=invalid?"当前配置不可用，请重新选择":({
  default:"帧生成倍率会自动匹配可用的生成器",mvfg:"运动矢量插帧，高倍率会增加负载和延迟",
  goosefg:"仅支持 2×，需开启超分",
  xess:"非 Arc 显卡最高 2×",fsr:"跨显卡 2×，与超分方案独立",dlss:"以驱动上报的实际倍率为准"
 })[gen]||"请重新选择帧生成器";
 if($("upscaler").value==="off")$("fg-help").textContent=localText("启用超分后可用","Enable upscaling to use this");
 $("sl-state").textContent=$("dlss-addon").value!=="stock"?localText("第三方扩展，实际倍率取决于运行时","Third-party extension. Rate depends on runtime support."):state.adapter?.mfgCompatible&&!dlssLimit()?localText("官方后端不可用，可手动选择 MFG 或 INT8 扩展","Native DLSS FG unavailable. Optional MFG or INT8 extensions."):!state.components.streamline?.ready?"Streamline 组件缺失":!(state.adapter?.dlssMultiplier>=2)?"已随包提供 · 当前显卡不支持 DLSS 帧生成":active==="dlss"&&rate!=="off"?"已选用 Streamline，启动时检测驱动支持":"组件已就绪 · 选择 DLSS 帧生成器时使用";
}

let heapPending=false;
function heapState(){
 const active=native&&state.adapter?.nvidia,row=$("heap-row");
 row.hidden=!active;
 if(!active)return;
 const bytes=audit?.heapBytes??-1;
 const ready=bytes>=1073741824&&audit?.heapOk;
 const current=bytes===0?localText("驱动默认值","Driver default"):bytes<0?"":Math.floor(bytes/1048576)+" MiB";
 const busy=checking||heapPending;
 row.className="check"+(busy?" searching":!audit?"":ready?" passed":" failed");
 row.firstElementChild.textContent=busy?"":!audit?"…":ready?"✓":"!";
 $("heap-current").textContent=heapPending?localText("等待管理员授权并验证设置…","Waiting for administrator approval and verification…"):
  checking?tr("读取中…"):!audit?tr("请重新核验"):bytes<0?tr(audit.heapError||"无法读取着色器堆设置。"):
  localText("当前 ","Current ")+current+(ready?"":localText(" · 请选择容量"," · Choose a size"));
 for(const btn of row.querySelectorAll("[data-mb]")){
  const chosen=bytes===Number(btn.dataset.mb)*1048576;
  btn.setAttribute("aria-pressed",String(chosen));
  btn.disabled=chosen||busy||working||state.busy||bytes<0||!!graphicsWrite;
 }
}
async function setHeap(mb){
 if(!native||!state.adapter?.nvidia||heapPending||checking||working||state.busy||!$("setup").open)return;
 heapPending=true;updateActions();
 let message="";
 try{
  const bytes=await call("heap",{mb});
  message=bytes===null?localText("已取消管理员授权，设置未变。","Administrator prompt canceled. Settings unchanged."):
   localText("已保存，正在核对驱动设置。","Saved. Verifying driver settings.");
 }catch(e){message=e.message;}
 finally{
  // Even a cancelled elevation invalidates the earlier native check.
  heapPending=false;clearAudit();await runChecks();
  if(message)notify(message);
 }
}
function connectControls(){
 $("addon-link").onclick=()=>{show("display");scrollToOption($("dlss-addon"));};
 const saveAddon=$("dlss-addon").onchange;
 $("dlss-addon").onchange=()=>{
  if($("generator").value==="dlss"&&!maxGeneration("dlss"))$("generator").value="default";
  setRates($("generation").value);saveAddon();return persistGraphics();
 };
 $("generator").onchange=()=>{
  setRates($("generator").value==="default"?"default":$("generation").value);return persistGraphics();
 };
 // Leave automatic selection active. Resolving a rate into a fixed backend
 // here would shrink the slider after release and move its thumb again.
 for(const btn of $("heap").querySelectorAll("[data-mb]"))btn.onclick=()=>setHeap(btn.dataset.mb);
 $("welcome-logo").append(document.querySelector(".brand svg").cloneNode(true));
 for(const picker of [$("language"),$("update-language")])picker.onchange=()=>setLanguage(picker.value,true);
 $("first-language").onchange=()=>setLanguage($("first-language").value,false);
 $("next").onclick=()=>{
  setLanguage($("first-language").value,true);
  $("welcome").close();show("setup");
 };
 $("back-language").onclick=()=>{if(working||graphicsWrite||heapPending)return;$("setup").close();openSheet("welcome");};
 setLanguage(savedLanguage()||"zh-CN",false);
}
