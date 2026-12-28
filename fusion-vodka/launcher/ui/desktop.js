"use strict";
const expanded=new Set();
let scanBusy=false, scanDone=false, copying=false, sources=[], copyTarget, keyData=null, rescan=false;
function openSheet(id){
 const d=$(id);
 if(!d.open)d.showModal();
 $("message").hidden=true;
}
function lockedSheet(d){return (needsSetup||heapPending)&&(d.id==="welcome"||d.id==="setup");}
async function closeSheet(d){
 if(lockedSheet(d)||copying||working)return;
 d.close();
}
let scanReport=null;
function transferText(zh,en){return language==="en"?en:zh;}
function transferStatus(text,short=text){
 $("scan-status").textContent=text;
 $("setup-found").textContent=short;
 for(const id of ["scan-status","setup-found"])$(id).classList.toggle("is-searching",scanBusy);
}
function scanMessage(){
 const L=transferText,r=scanReport;
 if(!r)return;
 const n=Number(r.visited||0).toLocaleString(language);
 const counts=L("管线 "+r.caches+" 处","Pipelines "+r.caches)+" · "+(r.title?L("存档 "+r.saves+" 处","Saves "+r.saves):L("选游戏目录后匹配存档","Select a game folder to match saves"));
 const detail=L("已检查 "+n+" 个目录",n+" folders checked");
 if(scanBusy){
  const stage=r.stage==="manual"?L("查找所选目录","Selected folder"):r.stage==="drives"?L("查找本机磁盘","Searching local drives"):L("检查常用缓存位置","Checking known caches");
  $("scan-title").textContent=stage;
  transferStatus(detail+" · "+counts,stage+" · "+n+" · "+L("管线 "+r.caches+" 处","Pipelines "+r.caches));
 }else{
  $("scan-title").textContent=L("存档与管线来源","Saves and pipeline sources");
  const note=r.stopped?L("启动游戏时已停止查找","Search stopped on launch"):
   r.partial?L("搜索范围有限，可另选目录","Partial scan. Browse for other folders"):
   r.manual&&!r.matched?L("所选目录没有兼容数据","No compatible files in that folder"):"";
  transferStatus([counts,detail,note].filter(Boolean).join(" · "),[counts,note].filter(Boolean).join(" · "));
 }
}
function refreshTransferLanguage(){
 if(!$("setup-rescan")){
  const again=node("button","link");again.id="setup-rescan";again.type="button";
  again.onclick=()=>findSources();$("setup-found").after(again);
 }
 $("setup-rescan").textContent=transferText("重新查找","Search again");
 scanMessage();renderSources();
}
// Enumerate file metadata only on this page. The launch checks just read the
// portable indexes. Keep at most one disk walk in flight and ignore stale replies.
let vodkaSites=[],usageEpoch=0,measuring=false;
const usageById=new Map();
function cacheSize(n){
 if(n>=1073741824)return (n/1073741824).toFixed(2)+" GiB";
 if(n>=1048576)return (n/1048576).toFixed(2)+" MiB";
 return n>=1024?Math.ceil(n/1024)+" KiB":n+" B";
}
function stopUsage(clear=false){
 ++usageEpoch;
 if(measuring&&native)call("cancelUsage").catch(()=>{});
 measuring=false;
 if(clear)usageById.clear();
}
function cacheLine(target,id,local=false){
 const L=transferText,u=usageById.get(id);
 target.replaceChildren();
 if(!u){
  target.textContent=u===null?L("容量读取失败，点击刷新重试","Size unavailable. Refresh to retry."):
    !native?L("请使用桌面启动器查看容量","Open the desktop launcher to view sizes"):
    scanBusy?L("查找结束后统计容量","Waiting for search"):L("正在统计容量…","Calculating size…");
  return;
 }
 const parts=[[L(local?"管线记录":"记录","Records"),u.indexBytes],[L("驱动编译结果","Driver cache"),u.blobBytes],
  [L("着色器","Shaders"),u.shaderBytes],[L("读取与镜像","Storage & images"),u.otherBytes]];
 const total=parts.reduce((sum,[,size])=>sum+size,0);
 const label=local?L("当前 Biggoose 缓存","Biggoose cache"):L("缓存合计","Total");
 const amount=(u.partial?L("已统计 ","Partial "):"")+cacheSize(total);
 if(!local){
  target.textContent=[label+" "+amount,...parts.slice(1).filter(([,n])=>n).map(([k,n])=>k+" "+cacheSize(n))].join("  ·  ");
  return;
 }
 const heading=node("div","usage-heading"),bar=node("div","usage-bar"),legend=node("div","usage-legend");
 heading.append(node("strong","",label),node("b","",amount),
  node("small","",L("其中管线 ","Pipelines ")+cacheSize(u.indexBytes+u.blobBytes)));
 bar.setAttribute("aria-hidden","true");bar.hidden=!total;
 parts.forEach(([name,n],i)=>{
  const segment=node("i","usage-"+i);segment.style.flexGrow=String(n);bar.append(segment);
  const cell=node("div","usage-"+i);cell.append(node("small","",name),node("strong","",cacheSize(n)));legend.append(cell);
 });
 target.append(heading,bar,legend);
}
function renderUsage(){
 const L=transferText;
 $("transfer-access").hidden=!state.busy;
 $("transfer-access").textContent=L("游戏运行中，可查找和查看数据，退出游戏后可导入。","You can browse while playing. Exit the game before importing.");
 $("refresh-usage").textContent=L("刷新容量","Refresh sizes");
 $("refresh-usage").disabled=!native||scanBusy||copying||measuring;
 cacheLine($("cache-local"),"",true);
 const other=$("cache-sites");other.replaceChildren();
 for(const site of vodkaSites.filter(x=>!x.source)){
  const wrap=node("div","lib"),info=node("div"),usage=node("small","cache-detail");
  usage.dataset.cacheId=site.id;
  info.append(node("strong","",L("Vodka 原版 · 未找到可合并的管线记录","Vodka · No mergeable pipeline records found")),usage,node("small","",site.path));
  wrap.append(info);other.append(wrap);
 }
 for(const el of document.querySelectorAll("[data-cache-id]"))cacheLine(el,el.dataset.cacheId);
}
async function measureUsage(){
 if(!native||page!=="transfer"||measuring||scanBusy||copying||working)return;
 const epoch=++usageEpoch;
 measuring=true;$("refresh-usage").disabled=true;
 try{
  do{
   const id=["",...Array.from(document.querySelectorAll("[data-cache-id]"),el=>el.dataset.cacheId)].find(id=>!usageById.has(id));
   if(id===undefined)return;
   let result;
   try{result=await call("cacheUsage",{id});}catch{result=null;}
   if(epoch!==usageEpoch||page!=="transfer")return;
   const valid=["indexBytes","blobBytes","shaderBytes","otherBytes"].every(k=>Number.isSafeInteger(result?.[k])&&result[k]>=0);
   usageById.set(id,valid?result:null);
   if(!id)cacheLine($("cache-local"),"",true);
   else for(const el of document.querySelectorAll("[data-cache-id]"))if(el.dataset.cacheId===id)cacheLine(el,id);
  }while(!scanBusy&&!copying&&!working);
 }finally{
  if(epoch===usageEpoch){measuring=false;$("refresh-usage").disabled=scanBusy||copying;}
 }
}
function renderSources(){
 const L=transferText;
 $("snapshot-title").textContent=L("本机存档备份","Local save backups");
 $("snapshot-help").textContent=L("保存当前游戏的 saves 和 storage，保留以前的备份。","Keep saves and storage together. Previous backups are preserved.");
 $("snapshot-new").textContent=L("立即备份","Back up now");
 $("snapshot-list").textContent=L("恢复备份","Restore backup");
 $("snapshot-new").disabled=$("snapshot-list").disabled=!native||state.busy||working||copying||scanBusy;
 for(const kind of ["save","cache"]){
  const list=sources.filter(x=>x.kind===kind),target=$(kind+"-list");
  $(kind+"-count").textContent=L(list.length+" 处",list.length+" sources");
  target.replaceChildren();
  if(!list.length)target.append(node("p","empty",scanBusy?L("查找中…","Searching…"):kind==="save"?
   L("未找到同一游戏的其他存档。","No matching saves found."):L("未找到兼容的管线记录。","No compatible pipeline records found.")));
  for(const item of (expanded.has(kind)?list:list.slice(0,3))){
   const save=kind==="save",history=item.format==="history";
   const row=node("div","lib"),info=node("div"),button=node("button","secondary",save?L("复制存档","Copy saves"):history?L("合并历史","Merge history"):L("合并管线","Merge pipelines"));
   const size=cacheSize(item.bytes);
   const top=node("strong","transfer-summary");
   if(!save)top.append(node("span","transfer-format",history?L("绘制历史","Draw history"):L("管线索引","Pipeline index")));
   const origin=!save&&vodkaSites.some(x=>x.source===item.id)?"Vodka · ":"";
   top.append(document.createTextNode(origin+item.date+" · "+item.count+L(" 个文件 · "," files · ")+(save?"":L("可合并 ","Mergeable "))+size));
   info.append(top);
   if(!save){const detail=node("small","cache-detail");detail.dataset.cacheId=item.id;info.append(detail);}
   info.append(node("small","",item.path));
   button.disabled=state.busy||working||scanBusy||copying;
   if(state.busy)button.title=L("退出游戏后可导入，避免覆盖正在使用的数据","Exit the game before importing active files");
   button.onclick=()=>{
    copyTarget=item;
    $("copy-source").textContent=item.path;
    $("copy-title").textContent=save?L("复制这份存档？","Copy these saves?"):history?L("合并绘制历史？","Merge draw history?"):L("合并这些渲染管线？","Merge these pipelines?");
    $("copy-note").textContent=save?L("将备份并替换对应的本地存档目录。游戏设置和源存档保持不变。","Back up and replace the matching save folders. Settings and source files stay intact."):
     history?L("仅合并绘制历史，保留本机的管线索引与驱动缓存。","Merge history only. Local indexes and driver caches stay intact."):
     L("按记录去重合并，并备份原有索引。驱动专用缓存不会复制。","Back up the indexes and merge unique records. Driver caches stay local.");
    openSheet("confirm-import");
   };
   row.append(info,button);target.append(row);
  }
  if(list.length>3){
   const more=node("button","more-sources link",expanded.has(kind)?L("收起","Show less"):L("查看其余 "+(list.length-3)+" 处","Show "+(list.length-3)+" more"));
   more.onclick=()=>{if(expanded.has(kind))expanded.delete(kind);else expanded.add(kind);renderSources();};
   target.append(more);
  }
 }
 renderUsage();measureUsage();
 for(const id of ["scan","browse","setup-rescan"])if($(id))$(id).disabled=scanBusy||copying;
}
async function findSources(manual=false){
 const L=transferText;
 if(!native){transferStatus(L("请打开 Biggoose.exe 查找本机数据。","Open Biggoose.exe to search this PC."));return;}
 if(scanBusy||copying||working||(manual&&needsSetup))return;
 stopUsage(true);
 if(!manual)scanDone=false;
 scanBusy=true;
 const previous=scanReport;
 scanReport=null;
 transferStatus(manual?L("等待选择目录…","Waiting for a folder…"):L("正在查找旧版管线和存档…","Looking for pipelines and saves in the background."));
 $("scan-title").textContent=manual?L("手动选择","Select folder"):L("正在查找本机数据","Searching this PC");
 refreshTransferLanguage();home();
 let active=true,poll;
 async function progress(){
  try{
   const p=await call("scanProgress");
   if(active&&p&&p.stage!=="idle"){
    scanReport={...p,title:config().game};scanMessage();
   }
  }catch{/* A progress failure should never interrupt the actual scan. */}
  if(active)poll=setTimeout(progress,450);
 }
 poll=setTimeout(progress,300);
 let failure="";
 try{
  const result=await call(manual?"browse":"scan");
  if(!result){scanReport=manual?previous:null;failure=L("已取消选择。","Selection canceled.");return;}
  if(!Array.isArray(result.items))throw Error(L("查找未完成，请重新查找","Search incomplete. Try again."));
  if(!manual)scanDone=result.stopped===false&&!rescan;
  sources=result.items;vodkaSites=result.vodka||[];
  const saves=sources.filter(x=>x.kind==="save").length;
  scanReport={manual,saves,caches:sources.length-saves,title:result.title,visited:result.visited,partial:result.partial,stopped:result.stopped,matched:result.matched};
  expanded.clear();
 }catch(e){scanReport=manual?previous:null;failure=e.message;}
 finally{
  active=false;clearTimeout(poll);scanBusy=false;
  $("scan-title").textContent=L("存档与管线来源","Saves and pipeline sources");
  if(failure)transferStatus(failure);else scanMessage();
  renderSources();home();
  if(rescan){rescan=false;if(!working)findSources();}
 }
}
async function localSaves(create){
 if(scanBusy||copying||working||state.busy||!native)return;
 stopUsage();copying=true;working=true;
 const L=transferText,result=$("copy-result");
 result.hidden=false;result.textContent=create?L("正在复制并校验存档…","Copying and verifying saves…"):L("正在查找备份…","Looking for backups…");
 renderSources();home();
 try{
  const data=await call(create?"backupSaves":"listBackups");
  if(create){result.textContent=L("已备份到 ","Backed up to ")+data;return;}
  if(!data?.length){result.textContent=L("当前游戏还没有可恢复的手动备份。","No manual backups found for this game.");return;}
  result.hidden=true;
  $("local-saves-title").textContent=L("选择要恢复的存档","Select a save backup");
  $("local-saves-close").textContent=L("关闭","Close");
  const list=$("local-saves-list");list.replaceChildren();
  for(const item of data){
   const row=node("div","lib"),info=node("div"),restore=node("button","secondary",L("恢复","Restore"));
   info.append(node("strong","",item.date+" · "+cacheSize(item.bytes)),node("small","",item.path));
   restore.onclick=()=>{
    $("local-saves").close();copyTarget=item;
    $("copy-source").textContent=item.date+" · "+item.path;
    $("copy-title").textContent=L("恢复这份存档？","Restore this backup?");
    $("copy-note").textContent=L("当前对应目录会先保存在 migration-backups 中，再用所选备份替换。","The current matching folders will be saved in migration-backups before replacement.");
    openSheet("confirm-import");
   };
   row.append(info,restore);list.append(row);
  }
  openSheet("local-saves");
 }catch(e){
  result.textContent=e.message==="SPACE"?L("磁盘可用空间不足。","Not enough disk space."):
   e.message==="TITLE"?L("请先设置有效的游戏目录。","Select a valid game folder first."):
   L("备份操作未完成，请检查存档、磁盘和文件权限。","Check your saves, free space and file permissions. ")+(english()?"":e.message);
 }finally{copying=false;working=false;home();renderSources();if(!result.hidden)result.scrollIntoView({block:"nearest"});}
}
async function copyData(){
 if(!copyTarget||scanBusy||copying||working||state.busy)return;
 $("confirm-import").close();
 stopUsage();copying=true;working=true;
 const L=transferText,save=copyTarget.kind==="save",history=copyTarget.format==="history";
 const result=$("copy-result");result.hidden=false;
 result.textContent=L("正在校验和复制数据，请勿退出启动器…","Checking and copying data. Keep the launcher open…");
 renderSources();home();
 try{
  const r=await call("import",{id:copyTarget.id});
  if(!save)usageById.delete("");
  const unit=save?L(" 个存档文件"," save files"):history?L(" 条绘制历史"," draw history entries"):L(" 条管线、着色器和绘制记录"," pipeline, shader and draw records");
  const status=r.added?L("已导入 ","Imported ")+r.added+unit:L("没有需要合并的新记录。","No new records to merge.");
  result.textContent=status+(r.backup?L(" · 备份位置 "," · Backup ")+r.backup:"");
 }catch(e){result.textContent=L("复制未完成 · ","Copy failed · ")+e.message;}
 finally{copyTarget=null;copying=false;working=false;home();renderSources();result.scrollIntoView({block:"nearest"});}
}
async function openDesktop(op,button,name){
 const L=transferText,link=op==="link"||op==="updateRelease";
 if(!native){notify(L("请用 Biggoose.exe 打开","Open Biggoose.exe"));return;}
 if(button.disabled)return;
 button.disabled=true;
 try{
  const r=await call(op,name?{name}:{});
  if(!r?.target||r.opened&&(!link||!["douyin","bilibili"].includes(name)))return;
  if(r.opened)notify(L("已发送到默认浏览器","Sent to default browser"));
  else notify(L("系统未能打开","Could not open")+(r.code?" ("+r.code+")":""));
  const copy=node("button","link",link?L("复制链接","Copy link"):L("复制路径","Copy path"));
  copy.type="button";
  copy.onclick=async()=>{
   try{await call("logCopy",{text:r.target});notify(L("已复制","Copied"));}
   catch{
    const field=node("input");field.readOnly=true;field.value=r.target;
    copy.replaceWith(field);field.select();
   }
  };
  $("message").append("  ",copy);
  clearTimeout(timer);timer=setTimeout(()=>$("message").hidden=true,r.opened?8000:18000);
 }catch(e){notify(e.message);}
 finally{button.disabled=false;}
}
function connectDesktop(){
 document.querySelectorAll("[data-dismiss]").forEach(b=>b.onclick=()=>closeSheet(b.closest("dialog")));
 document.querySelectorAll("dialog").forEach(d=>{
  d.oncancel=e=>{if(lockedSheet(d)||copying||working||heapPending)e.preventDefault();};
  d.onclose=()=>{
   if(d.contains($("message"))){$("message").hidden=true;document.body.append($("message"));}
   if(lockedSheet(d)&&!$("welcome").open&&!$("setup").open)show("setup");
  };
 });
 const system=op=>{if(native)call(op).catch(e=>notify(e.message));};
 for(const btn of document.querySelectorAll("[data-exit]"))btn.onclick=()=>$("close-window").click();
 $("minimize").onclick=()=>system("minimize");
 $("close-window").onclick=async()=>{
  if(advancedWritePending()&&!(await flushAdvanced()))return;
  if(heapPending||graphicsWrite&&!(await graphicsWrite))return;
  if(keyWritePending()&&!(await saveKeys()))return;
  system("close");
 };
 document.querySelectorAll("[data-drag]").forEach(area=>area.onmousedown=e=>{
  if(e.button===0&&!e.target.closest("button,input,select")){e.preventDefault();system("drag");}
 });
 document.querySelectorAll("[data-link]").forEach(btn=>btn.onclick=()=>openDesktop("link",btn,btn.dataset.link));
 $("mods-folder").onclick=()=>openDesktop("modsFolder",$("mods-folder"));
 $("mods-refresh").onclick=showMods;
 connectKeymap();
 $("refresh-usage").onclick=()=>{stopUsage(true);renderUsage();measureUsage();};
 $("scan").onclick=()=>findSources();
 $("browse").onclick=()=>findSources(true);
 $("backups").onclick=()=>openDesktop("backups",$("backups"));
 $("snapshot-new").onclick=()=>localSaves(true);
 $("snapshot-list").onclick=()=>localSaves(false);
 $("do-copy").onclick=copyData;
}
let modListSequence=0,readingMods=null;
async function showMods(){
 const seq=++modListSequence;
 void addons.loadKeys();
 const list=$("mods-list");
 if(!native){list.replaceChildren(node("p","empty","使用桌面启动器管理本机模组。"));return;}
 try{
  $("mods-progress").hidden=false;
  $("mods-progress").textContent=transferText("正在核对本地模组和框架…","Checking local mods and frameworks…");
  $("mod-store").inert=true;
  if(!readingMods)readingMods=call("mods").finally(()=>{readingMods=null;});
  const {items,off,coopFiles,vise,bundled}=await readingMods;
  if(seq!==modListSequence)return;
  list.replaceChildren();
  if(off)list.append(node("p","empty",transferText("环境变量已禁用外部模组。","External mods disabled by the environment.")));
  const remaining=addons.syncMods(items,off,coopFiles,vise,bundled);
  list.hidden=!remaining.length&&!off;
  for(const item of remaining){
   const row=node("div","lib"),info=node("div"),toggle=node("button","secondary",item.enabled?transferText("停用","Disable"):transferText("启用","Enable"));
   const status=transferText(item.status,({"已集成，外部文件将跳过":"Built in, external copy skipped","同时存在启用和停用文件":"Enabled and disabled copies coexist","同名文件优先从外部目录加载":"An external copy takes precedence"})[item.status]||(item.enabled?"Enabled":"Disabled"));
   info.append(node("strong","",addons.pluginLabel(item.name)),node("small","",status+" · "+item.path));row.append(info,toggle);
   if(/^ViceMenu\.asi(\.disabled)?$/i.test(item.name)&&!item.blocked){
    const edit=node("button","link",transferText("按键","Keys"));
    edit.disabled=state.busy;edit.onclick=()=>addons.editModKeys("vicemenu");
    row.insertBefore(edit,toggle);
   }
   toggle.disabled=item.blocked||state.busy||off;
   if(state.busy)toggle.title=transferText("退出游戏后可切换模组","Exit the game to switch mods");
   toggle.onclick=async()=>{
    toggle.disabled=true;
    try{await call("toggleMod",{name:item.name,host:item.viaVise?"vise":"mods"});}
    catch(e){notify(english()?"Unable to switch plugin. Check its dependencies and file permissions.":e.message);}
    await showMods();
   };
   list.append(row);
  }
 }catch(e){
  if(seq===modListSequence){list.hidden=false;list.replaceChildren(node("p","empty",addons.problem(e)));}
 }finally{
  if(seq===modListSequence){$("mod-store").inert=false;$("mods-progress").hidden=true;}
 }
}
