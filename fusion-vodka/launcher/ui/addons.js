"use strict";
const addons=(()=>{
 const L=(zh,en)=>localText(zh,en);
 let model={route:"",status:"checking"},sequence=0,job="",preview=null,committing=false;
 const route=()=>model.route;
 const on=()=>advancedEditor.setting("neural_rendering")==="on";
 const ready=()=>model.status==="ready"&&state.components?.[route()]?.ready;
 const titles={
  vice:["插件框架 · ViceHook","ViceHook"],housing:["房产与经营 · Vice Living","Vice Living"],
  creator:["角色捏脸 · Character Creator","Character Creator"],radio:["车载音乐 · Spotify Radio","Spotify Radio"],
  life:["沉浸驾驶与互动 · LivingVice","LivingVice"],pocket:["随身背包 · Deep Pockets","Deep Pockets"],
  coop:["本地双人分屏 · Friendzone","Friendzone"]
 };
 function pluginLabel(file){
  const base=file.replace(/\.disabled$/i,"").replace(/\.(dll|asi)$/i,"").toLowerCase();
  const label={vicehook:"插件加载框架",vicemenu:"可选游戏菜单",viceliving:"房产与经营",charactercreator:"角色捏脸",
   livingvice:"沉浸驾驶与互动",deeppockets:"随身背包",vi_radio:"车载音乐",worldsmith:"单人模组"}[base];
  return typeof label==="string"?L(label+" · "+file,file):file;
 }
 const errors={
  VISE_OFF:["请先打开 VISE 开关。","Turn on VISE first."],
  VISE_USED:["请先关闭背包和房产，再关闭 VISE。","Turn off Deep Pockets and Vice Living before disabling VISE."],
  SPACE:["可用空间不足，无法展开内置模组。","Not enough space to unpack the bundled mods."],
  DARNER:["此补丁仅支持 Darner。已购用户请使用模组页的终极版 DLC 开关。","This Ultimate Edition patch is for Darner only. BigGoose uses Vodka. Nothing installed."],
  BUNDLE:["此模组需要完整资源，请使用对应的下载按钮。","Use the dedicated download button to include this mod’s resources."],
  NEED_HOOK:["请先安装并启用 ViceHook.dll，或选择安装但停用。","Enable ViceHook.dll first or install disabled."],
  NEED_VISE:["需要 VISE。房产还需 Luau，背包还需 ViceHook 桥接组件。可先安装但停用。","Requires VISE with Luau for housing or the ViceHook bridge for inventory. You can install disabled."],
  BUSY:["请退出游戏并等待当前任务完成。","Exit the game and wait for the current task to finish."],
  STALE:["预览已过期，请重新选择文件。","Preview expired. Select the file again."],
  FORMAT:["请选择包含 x64 ASI 或 DLL 的 ZIP，或直接选择插件文件。","Select an x64 ASI, DLL or a ZIP containing those plugins."],
  UNSAFE:["压缩包内含不安全的路径或链接，已停止导入。","The archive contains an unsafe path or link."],
  LINK:["请选择实际文件和目录，不支持链接。","Choose a regular file and folder, not a link."],
  X64:["插件不是有效的 Windows x64 DLL 或 ASI。","This plugin is not a valid Windows x64 DLL or ASI."],
  GPU:["当前显卡没有匹配的 DLSS 5 模型。","No matching DLSS 5 model for this GPU."],
  PROXY:["包内有代理加载器或保留组件，请单独选择兼容的插件。","This package includes a proxy or a reserved library. Choose the plugin separately."],
  DUP:["压缩包内有同名文件，请解压后单独选择。","Duplicate names found. Extract and choose a single file."],
  SIZE:["文件大小或数量超出限制。","File size or count exceeds the import limit."],
  NO_MODS:["LARP_NO_MODS 已禁用外部模组，可先停用安装。","LARP_NO_MODS blocks plugins. Install disabled instead."],
  CONFLICT:["已有同名文件，未覆盖。请在模组目录检查已启用和已停用的插件。","An existing file was preserved. Check both enabled and disabled plugins in the mods folder."],
  MODEL:["模型与显卡或版本不匹配，请导入 NR v0.10.11 完整 ZIP 或对应的 nvngx_dlssnr.dll。","Model mismatch. Import the standalone NR v0.10.11 ZIP or the matching nvngx_dlssnr.dll."],
  HASH:["文件校验失败，未安装。请重新下载。","Checksum mismatch. Nothing installed. Download the file again."],
  NETWORK:["连接失败，请重试或从发布页下载后导入。","Connection failed. Retry or import an archive from the release page."],
  RANGE:["网络不支持分段下载。请从发布页获取 standalone ZIP 后导入。","Range requests unavailable. Download the standalone ZIP from Releases and import it."],
  ACCESS:["无法写入，请检查目录权限或文件占用。","Check folder permissions and close programs using these files."]
 };
 function problem(e,isModel=false){
  const key=isModel&&e.message==="FORMAT"?"MODEL":e.message;
  return errors[key]?L(...errors[key]):L("操作未完成，请检查文件、可用空间和网络。","Operation incomplete. Check the file, disk space and network.");
 }
 function restriction(){
  if($("upscaler").value==="off")return L("请先开启超分。","Enable upscaling first.");
  const rate=$("generation").value;
  if(route()==="openNR"&&$("dlss-addon").value==="mfg"&&/^[2-4]x$/.test(rate)&&activeGenerator($("generator").value,rate)==="dlss")
   return L("请先关闭 MFG 扩展或切换帧生成器。","Disable the MFG extension or change frame generator first.");
  return "";
 }
 function reason(){
  if(model.status==="checking")return L("正在校验模型…","Checking model…");
  if(!route())return L(...errors.GPU);
  if(!ready())return L("请在上方 DLSS 5 区域下载或导入模型。","Download or import a model in the DLSS 5 section above.");
  return restriction();
 }
 let binding=null,saving=false,readId=0;
 function refreshKeys(){
  const menu=$("ws-menu"),action=$("ws-action");
  if(binding){menu.value=String(binding.menu);action.value=String(binding.action);}
  const locked=!binding||saving||state.busy||working;
  menu.disabled=action.disabled=$("ws-reset").disabled=locked;
  for(const [sel,other] of [[menu,action],[action,menu]])
   for(const option of sel.options)option.disabled=option.value===other.value;
  $("wsfp-keys").textContent=L("第一人称","First person")+" · "+currentKey("wsfp","F5");
  $("wspad-keys").textContent=L("手柄组合键","Controller combos");
  $("wsfp-keys").disabled=$("wspad-keys").disabled=locked;
  $("ws-menu-label").textContent=L("菜单键","Menu key");
  $("ws-action-label").textContent=L("操作键","Action key");
  $("ws-more").textContent=$("ws-options").hidden?L("设置","Settings"):L("收起","Close");
  $("ws-reset").textContent=L("恢复 F4 / F3","Reset F4 / F3");
  const warn=[menu.value,action.value].some(k=>k==="9"||k==="10");
  $("trainer-summary").textContent=L("生成载具与人物。F"+menu.value+" 开关菜单，F"+action.value+" 执行提示操作。","Spawn vehicles and characters. F"+menu.value+" toggles the menu. F"+action.value+" performs the prompted action.")+
   (warn?L(" F9 / F10 与游戏界面快捷键重叠。"," F9 / F10 overlap with game controls."):"")+" · worldsmith by worldsmithh";
  for(const [key,id] of [["trainer","ws-status"],["ultimate","ultimate-status"]]){
   const label=$(key+"-enabled").checked?L("已开启","On"):L("已关闭","Off");
   if($(id).textContent!==label)$(id).textContent=label;
  }
 }
 async function loadKeys(){
  if(!native||saving)return;
  const id=++readId;
  try{
   const result=await call("trainerBindings");
   if(id!==readId)return;
   binding=result;home();
  }catch{if(id===readId){binding=null;refreshKeys();}}
 }
 async function saveKeys(reset){
  if(saving||!binding||working||state.busy){refreshKeys();return;}
  const menu=reset?"4":$("ws-menu").value,action=reset?"3":$("ws-action").value;
  if(menu===action){refreshKeys();notify(L("菜单键与操作键不能相同。","Choose two different keys."));return;}
  const fp=profiles.get("wsfp")?.values[0]||"F5";
  if(["F"+menu,"F"+action].includes(fp)&&fp!=="F"+binding.menu&&fp!=="F"+binding.action){
   refreshKeys();notify(L("与第一人称快捷键重复，请先调整第一人称按键。","Change the first-person key first."));return;
  }
  ++readId;saving=true;refreshKeys();
  try{
   binding=await call("saveTrainerBindings",{menu,action,revision:binding.revision});
   notify(L("快捷键已保存，下次启动生效。","Keys saved for the next launch."));
  }catch(e){
   notify(e.message==="STALE"?L("游戏设置已更新，请重新选择按键。","Settings changed. Select the keys again."):L("保存失败，请退出游戏并检查 data 目录。","Close the game and check write access to data."));
   saving=false;await loadKeys();
  }finally{saving=false;refreshKeys();home();}
 }
 const labels={
  wsfp:["第一人称|First person"],wspad:["第一人称|First person","执行提示操作|Prompt action"],
  creator:["打开捏脸菜单|Open character creator"],vicemenu:["打开菜单|Open menu"],
  vice:["控制台|Console","重新加载插件|Reload plugins"],radio:["手柄切歌|Controller track controls"],
  coop:["打开双人菜单|Open co-op menu","清爽录制|Clean recording","幽灵观察|Ghost observer","穿墙移动|Noclip","第一人称|First person"],
  life:["定速巡航|Cruise control","双闪|Hazard lights","车锁|Lock vehicle","左转向灯|Left signal","右转向灯|Right signal","停电|Blackout","切换模组|Toggle mod","重载配置|Reload settings"],
  pocket:["开关背包 / 长按快切|Open / hold for quick row","上一页|Previous tab","下一页|Next tab","上一筛选|Previous filter","下一筛选|Next filter","搜索|Search","上|Up","左|Left","下|Down","右|Right","第二操作|Second action","第三操作|Third action","收藏|Favourite","重命名|Rename","更多操作|More actions","撤销|Undo","切换角色|Switch character"]
 };
 const keyNames={Semicolon:";",Apostrophe:"'",LBracket:"[",RBracket:"]",Comma:",",Period:"."};
 const profiles=new Map();
 const displayKey=k=>k==="true"?L("开启","On"):k==="false"?L("关闭","Off"):k?.toLowerCase()==="none"?L("未绑定","Unbound"):keyNames[k]||k;
 const currentKey=(id,fallback,i=0)=>displayKey(profiles.get(id)?.values[i]||fallback);
 let keySession=0;
 async function readModKeys(){
  const seq=++keySession;
  const groups=Object.keys(labels).filter(k=>k==="wsfp"||installed.has(k)||k==="coop"&&coopFiles||k==="vicemenu"&&installed.has("vice"));
  let results;
  try{results=await call("modKeySummaries",{groups:groups.join(",")});}
  catch{results=null;}
  if(seq!==keySession)return;
  profiles.clear();
  for(const k of groups)if(results?.[k]?.values)profiles.set(k,results[k]);
  render();
 }
 async function editModKeys(group){
  if(group==="housing"){
   await show("keymap");
   if(page==="keymap"){
    $("key-filter").value="DpadUp";filterKeys();
    keyRows.get("DpadUp")?.input.focus();
    notify(L("房产和游戏手机共用方向键上，修改会同时生效。","Housing shares the game's D-pad up / phone binding."));
   }
   return;
  }
  const isWorld=group==="wsfp"||group==="wspad";
  const dialog=$("modkeys"),list=$("modkeys-list"),note=$("modkeys-note"),save=$("modkeys-save"),cancel=$("modkeys-cancel"),reset=$("modkeys-reset");
  if(dialog.open||state.busy||working)return;
  let profile;
  try{profile=await call("modBindings",{group});}
  catch(e){notify(L("无法读取按键，请检查模组配置文件是否有重复项。","Cannot read keys. Check for duplicate settings."));return;}
  if(!profile||dialog.open||state.busy||working)return;
  profiles.set(group,profile);
  const {fields,defaults,options,values,revision}=profile;
  $("modkeys-title").textContent=(isWorld?"WorldSmith":group==="vicemenu"?"ViceMenu":L(...titles[group]))+L(" · 按键"," · Keys");
  $("modkeys-guide").textContent=group==="radio"?L("键盘使用系统媒体键。手柄按住方向键左，B 下一首，X 上一首。","Keyboard uses system media keys. Hold D-pad left and press B for next or X for previous."):
   L("从列表选择按键，保存后下次启动生效。","Choose keys below. Changes apply on the next launch.");
  cancel.textContent=L("取消","Cancel");reset.textContent=L("恢复默认","Reset defaults");save.textContent=L("保存","Save");
  list.replaceChildren();note.textContent="";
  const inputs=fields.map((field,i)=>{
   const row=node("label","modkey-row"),select=node("select");
   select.dataset.dropdown="";select.name=field;
   for(const key of new Set([...options,values[i]])){
    const option=new Option(displayKey(key),key);
    if(!options.includes(key))option.disabled=true;
    select.add(option);
   }
   select.value=values[i];
   row.append(node("span","",L(...labels[group][i].split("|"))),select);list.append(row);
   return select;
  });
  const validate=()=>{
   const keys=inputs.map(s=>s.value);
   const dup=keys.some((k,i)=>k.toLowerCase()!=="none"&&keys.indexOf(k)!==i);
   const changed=keys.some((k,i)=>k!==values[i]);
   const warnings=new Set();
   if(group!=="radio")for(const [i,k] of keys.entries()){
    if(k.toLowerCase()==="none"||k===values[i]&&keys.length>1)continue;
    if(["F9","F10"].includes(k))warnings.add(k);
    if(group==="coop")continue;
    if([$("ws-menu").value,$("ws-action").value].includes(k.replace(/^F/,""))&&k.startsWith("F"))warnings.add(k);
    for(const [other,p] of profiles){
     if(other===group||other==="coop"||other==="radio")continue;
     if((other==="pocket"?p.values.slice(0,1):p.values).some(v=>v.toUpperCase()===k.toUpperCase()))warnings.add(k);
    }
   }
   const clash=group==="wsfp"&&["ws-menu","ws-action"].some(id=>keys[0]==="F"+$(id).value);
   save.disabled=!changed||dup||clash;
   note.textContent=dup||clash?L("同一模组内不能重复，请调整冲突的按键。","Choose different keys within this mod."):
    warnings.size?L("可能与其他模组或游戏快捷键冲突 · ","May conflict with other shortcuts · ")+[...warnings].join(", "):"";
  };
  inputs.forEach(s=>s.onchange=validate);
  reset.onclick=()=>{inputs.forEach((s,i)=>s.value=defaults[i]);validate();};
  cancel.onclick=()=>dialog.close();
  dialog.oncancel=e=>{if(cancel.disabled)e.preventDefault();};
  save.onclick=async()=>{
   const changes={};
   inputs.forEach((s,i)=>{if(s.value!==values[i])changes[fields[i]]=s.value;});
   for(const b of [save,cancel,reset,...inputs])b.disabled=true;
   try{
    const result=await call("saveModBindings",{group,revision,changes});
    ++keySession;profiles.set(group,result);dialog.close();render();
    if(isWorld)await loadKeys();
    notify(L("按键已保存，下次启动生效。","Keys saved for the next launch."));
   }catch(e){
    note.textContent=e.message==="STALE"?L("文件已变化，请关闭并重新打开按键设置。","Settings changed. Close and reopen the editor."):L("无法保存，请退出游戏并检查按键及文件权限。","Close the game and check key choices and file permissions.");
   }finally{for(const b of [save,cancel,reset,...inputs])b.disabled=false;}
  };
  validate();openSheet("modkeys");list.parentElement.scrollTop=0;
 }
 const providers={vice:"vicehook.dll",housing:"viceliving.asi",creator:"charactercreator.asi",life:"livingvice.asi",pocket:"deeppockets.asi",radio:"vi_radio.asi"};
 const installed=new Map();
 let modsOff=false,toggling=false;
 let coopFiles=false,viseState="missing",offline=false;
 function syncMods(items,off,hasCoop,vise,bundled){
  viseState=vise||"missing";offline=!!bundled;
  coopFiles=hasCoop===true;
  installed.clear();modsOff=off;
  const others=[];
  for(const item of items){
   const file=item.name.toLowerCase().replace(/\.disabled$/,"");
   const key=Object.keys(providers).find(k=>providers[k]===file);
   if(!key||item.blocked||installed.has(key)||(key==="pocket"&&!item.viaVise))others.push(item);
   else installed.set(key,item);
  }
  render();
  void readModKeys();
  return others;
 }
 async function chooseMod(key){
  const item=installed.get(key);
  if(!item)return prepare(key);
  if(toggling||state.busy||working||job||committing||modsOff)return;
  toggling=true;render();
  try{await call("toggleMod",{name:item.name,host:item.viaVise?"vise":"mods"});}
  catch(e){notify(errors[e.message]?problem(e):english()?"Check the required frameworks and exit the game before switching mods.":e.message);}
  finally{await showMods();toggling=false;render();}

 }
 function render(){
  const text=(id,t)=>{if($(id).textContent!==t)$(id).textContent=t;};
  const supported=!!route(),verified=ready(),locked=!native||state.busy||working||!!job||committing;
  const pending=model.status==="checking",legacy=route()==="openNR";
  text("nr-label",L("神经渲染","Neural Rendering"));
  const label=pending?L("正在校验","Checking"):!supported?L("不支持","Unavailable"):
   verified?(on()&&!restriction()?L("已开启 · 下次启动","On · next launch"):L("已校验","Verified")):
   model.status==="invalid"?L("模型不匹配","Model mismatch"):model.status==="blocked"?L("无法读取","Unreadable"):
   model.status==="missing"?L("缺少模型","Not installed"):L("请重新检测","Recheck");
  text("nr-badge",label);
  $("nr-badge").classList.toggle("verified",!!verified);
  const detail=legacy?L("openNR · 第三方实验模型，未签名 · 183 MiB","openNR · experimental unsigned third-party model · 183 MiB"):
   L("NVIDIA 签名模型 · 174 MiB","NVIDIA-signed model · 174 MiB");
  text("nr-info",pending?L("正在匹配显卡与本地文件…","Checking your GPU and files…"):!supported?L(...errors.GPU):
   detail+L("。需要 Windows 和 610.88 或更新的驱动。",". Requires Windows and driver 610.88 or newer. ")+
   (state.busy?L("请退出游戏后再修改。","Exit the game to make changes."):restriction()||(!verified?L("支持断点续传。","Resumable download."):"")));
  text("nr-install",restriction()?L("下载模型","Download model"):L("下载并开启","Download & enable"));
  text("nr-toggle",on()?L("关闭","Turn off"):L("开启","Turn on"));
  text("nr-refresh",L("重新检测","Recheck"));
  text("nr-import",L("导入 ZIP / DLL","Import ZIP / DLL"));
  $("nr-install").hidden=!!verified||!supported;
  $("nr-install").title=L("按显卡选择模型。下载完成后校验 SHA-256。","Checks the SHA-256 of the model selected for your GPU.");
  $("nr-import").hidden=!supported;
  $("nr-toggle").hidden=!verified&&!on();
  $("nr-toggle").disabled=locked||pending||!on()&&!!reason();
  $("nr-refresh").disabled=!native||pending||!!job;
  for(const k of ["nr-import","nr-install"])$(k).disabled=locked||pending||!supported;
  text("ultimate-title",L("终极版 DLC（已购）","Ultimate Edition DLC (owned)"));
  text("ultimate-guide",L("仅限已购买终极版升级的玩家。开启即声明已拥有，下次启动时生效。无需 Darner 补丁，不含额外游戏文件。","Enable only if you own the upgrade. This declares your purchase on the next launch. No Darner patch or game files included."));
  text("mod-list-title",L("模组列表","Mod list"));
  text("mod-language-label",L("菜单语言","Menu language"));
  text("mod-language-state",L("跟随启动器 · 简体中文","Follow launcher · English"));
  text("vise-title",L("脚本框架 · VISE","Script framework · VISE"));
  const available=viseState==="on"||viseState==="off";
  text("vise-guide",available?L("已内置 Luau 和 ViceHook 桥接组件。房产和背包需要开启此项。","Includes Luau and the ViceHook bridge. Enable for housing and inventory."):
    viseState==="conflict"?L("检测到其他版本或同名组件，已保留原文件。","Another version or conflicting files were preserved."):
    L("请先在上方导入模组扩展包。","Import the mod pack above first."));
  text("vise-switch",!available?L("不可用","Unavailable"):viseState==="on"?L("已开启","On"):L("已关闭","Off"));
  $("vise-switch").setAttribute("aria-checked",String(viseState==="on"));
  $("vise-switch").disabled=locked||toggling||!available||modsOff;
  $("vise-page").hidden=available;

  text("trainer-title",L("单人模组 · WorldSmith","WorldSmith · Single player"));
  refreshKeys();
  for(const [k,labels] of Object.entries(titles))text(k+"-title",L(...labels));
  text("life-guide",L("需 ViceHook。支持转向灯、定速巡航和锁车。锁车键 · ","Requires ViceHook. Adds turn signals, cruise control and locks. Lock key · ")+currentKey("life","PageDown",2));
  text("pocket-guide",L("管理武器、服装和物品。需 VISE 和 ViceHook 桥接组件。读档后轻按打开，长按快切 · ","Manage weapons, outfits and items. Requires the VISE ViceHook bridge. Tap to open, hold for loadouts · ")+currentKey("pocket","N"));
  text("coop-guide",coopFiles?
   L("双人版和运行库已就位。打开目录中的 Friendzone.exe，点击 Play，进游戏按 "+currentKey("coop","F5")+" 开启合作。需 RTX 显卡和手柄，建议关闭帧生成。","Co-op files and runtimes are present. Open Friendzone.exe, choose Play and press "+currentKey("coop","F5")+" in game. Requires RTX and a controller. Turn frame generation off for split screen."):
   L("独立双人版，需 RTX 显卡和手柄。运行目录中的 Friendzone.exe，选择游戏目录并安装，进游戏按 "+currentKey("coop","F5")+" 开启合作。分屏会降低帧率。","Separate co-op edition. Requires RTX and a controller. Run Friendzone.exe in its folder, select the game and install. Press "+currentKey("coop","F5")+" in game. Split screen reduces FPS."));
  text("coop-install",L("打开双人版目录","Open co-op folder"));
  text("housing-guide",L("购房、车库、家具、经营和宠物。开启 ViceHook 和 VISE 后，打开手机并翻到末页。","Homes, garages, furniture, businesses and pets. Enable ViceHook and VISE, then open the phone and go to the last phone page."));
  text("creator-guide",L("脸型、肤色、服饰和保存造型 · 945 KiB。启用 ViceHook 后按 "+currentKey("creator","End")+" 打开。","Face, skin, clothing and saved looks · 945 KiB. Enable ViceHook and press "+currentKey("creator","End")+"."));
  text("vise-page",L("VISE 依赖 ↗","Get VISE ↗"));
  text("housing-page",L("房产说明 ↗","Housing ↗"));
  text("creator-page",L("角色创建 ↗","Creator ↗"));
  text("mod-title",L("导入本地模组","Import local mods"));
  text("mod-language-help",L("WorldSmith、ViceMenu 和双人菜单下次启动时跟随中文。其他模组使用游戏语言或作者提供的文本。","WorldSmith, ViceMenu and the co-op menu use English on their next launch. Other plugins use game or author-provided text."));
  for(const k of ["vice","radio","housing","creator","life","pocket","coop"]){
   $(k+"-page").hidden=offline&&(k==="coop"?coopFiles:installed.has(k));
  }

  text("mod-guide",state.busy?L("退出游戏后可安装或切换模组。","Exit the game to install or switch mods."):
   L("ZIP 无需解压，也可单独选 x64 ASI 或 DLL。安装前可选择插件。","Choose a ZIP directly or a single x64 ASI or DLL. Review plugins before installing."));
  text("mod-import",L("选择文件","Choose file"));
  text("pack-title",offline?L("模组扩展包 · 已导入","Mod pack · imported"):L("模组扩展包 · 可选","Mod pack · optional"));
  text("pack-guide",offline?L("重新导入只补缺失文件，保留现有开关和设置。","Reimport to fill gaps. Your switches and settings stay intact."):
    L("含 VISE、Luau、ViceHook、房产等。直接选模组 ZIP，无需解压。新模组默认关闭。","Includes VISE, Luau, ViceHook, housing and more. Select the ZIP as is. New mods start disabled."));
  text("pack-import",L("导入模组包","Import pack"));
  text("pack-get",L("在线安装 · 289 MB","Install · 289 MB"));
  $("pack-get").hidden=offline;
  $("pack-get").disabled=$("pack-import").disabled=locked||toggling;
  text("vice-guide",L("房产、捏脸和沉浸驾驶需要开启此项。独立菜单 ViceMenu 跟随启动器语言。","Enable for housing, character creation and immersive driving. ViceMenu follows the launcher language."));
  text("radio-guide",L("在车载电台里播放 Spotify。需要桌面客户端，插件自带更新功能。","Play Spotify on the car radio. Requires the desktop app. The plugin has its own updater."));
  for(const key of ["nr","vice","radio","life","pocket","coop"])text(key+"-page",L("发布页 ↗","Releases ↗"));
  for(const k of [...Object.keys(providers),"coop"]){
   const b=$(k+"-keys");
   b.hidden=k==="coop"?!coopFiles:!installed.has(k);
   b.disabled=locked||toggling;
   b.textContent=k==="housing"?L("手机按键","Phone key"):k==="radio"?L("手柄按键","Controller"):L("按键","Keys");
   b.setAttribute("aria-label",L(...titles[k])+" · "+b.textContent);
  }
  $("mod-import").disabled=locked||toggling;
  for(const key of Object.keys(providers)){
   const b=$(key+"-install"),item=installed.get(key);
   // The catalog version describes the download, not a locally imported DLL.
   const version=$(key+"-title").nextElementSibling;
   if(version)version.hidden=!!item;
   b.disabled=locked||toggling||!!item&&modsOff;
   if(item){
    b.setAttribute("role","switch");b.setAttribute("aria-checked",String(item.enabled));
    b.setAttribute("aria-label",L(...titles[key]));
    text(b.id,item.enabled?L("已开启","On"):L("已关闭","Off"));
   }else{
    for(const attr of ["role","aria-checked","aria-label"])b.removeAttribute(attr);
    text(b.id,L("安装","Install"));
   }
  }
 }
 function setModel(value){
  model=value;
  if(route()&&state.components)state.components[route()]={...state.components[route()],ready:value.status==="ready"};
  advancedEditor.availability();syncControls();render();
 }
 async function inspect(){
  if(job)return;
  const token=++sequence;
  model={route:"",status:"checking"};render();
  try{
   const next=native?await call("nrStatus"):null;
   if(token!==sequence)return;
   setModel(next?.status?next:{route:"",status:"unsupported"});
  }catch{if(token===sequence)setModel({route:"",status:"blocked"});}
 }
 async function toggle(enable){
  if(enable&&reason()){notify(reason());return;}
  if(!await advancedEditor.setNR(enable))notify(L("设置未保存，请重新读取高级画面设置。","Setting not saved. Reload advanced graphics."));
  else notify(enable?L("已开启 DLSS 5，下次启动时生效。","DLSS 5 enabled for the next launch."):L("已关闭 DLSS 5。","DLSS 5 disabled."));
  render();
 }

 const chosen=()=>Array.from($("addon-files").querySelectorAll("input:checked"),c=>c.value);
 function selection(){
  const empty=chosen().length===0;
  $("addon-enable").disabled=$("addon-park").disabled=committing||empty;
 }
 function review(plan){
  preview=plan;
  $("addon-title").textContent=L("选择要安装的插件","Select plugins");
  $("addon-detail").textContent=L("仅导入勾选的插件及其同名配置。已存在的文件会保留。","Imports selected plugins and matching settings only. Existing files are preserved.");
  if(plan.bundle==="DeepPockets")$("addon-detail").textContent=L("安装到 VISE 插件目录，包含物品图片工具。需 VISE 和 ViceHook 桥接组件。","Installs into VISE plugins with the item picture tool. Requires the VISE ViceHook bridge.");
  else if(plan.bundle)$("addon-detail").textContent=plan.bundle==="ViceLiving"?
   L("包含房产资源、手机程序、插件和脚本。需 ViceHook 与 VISE，已有目录不会被覆盖。","Includes resources, phone executable, plugin and script. Requires ViceHook and VISE. Existing folders are preserved."):
   L("包含角色资源。需 ViceHook，已有目录不会被覆盖。","Includes character resources. Requires ViceHook. Existing folders are preserved.");
  $("addon-progress").hidden=true;
  const files=$("addon-files");
  for(const file of plan.plugins){
   const item=node("label"),box=node("input");
   box.type="checkbox";box.checked=true;box.value=file;box.onchange=selection;
   item.append(box,node("span","",pluginLabel(file)));files.append(item);
  }
  if(plan.settings?.length)files.append(node("small","",L("关联配置 · ","Settings · ")+plan.settings.join(", ")));
  $("addon-risk").textContent=L("启用后，插件会在下次启动时执行本机代码。请确认来源可信。","Enabled plugins run native code on next launch. Only enable plugins you trust.");
  $("addon-risk").hidden=$("addon-enable").hidden=$("addon-park").hidden=false;
  $("addon-enable").textContent=L("安装并启用","Install & enable");
  $("addon-park").textContent=L("安装但停用（默认）","Install disabled (default)");
  selection();
  $("addon-park").focus();
 }
 async function install(mode){
  if(!preview||committing||!chosen().length)return;
  committing=true;selection();$("addon-close").disabled=true;
  try{
   if(preview.bundle)$("addon-detail").textContent=L("正在校验并安装资源，请稍候…","Checking and installing resources…");
   const data=await call("installMods",{id:preview.id,selection:JSON.stringify(chosen()),mode});
   preview=null;$("addon-dialog").close();
   const result=$("mod-result");
   result.hidden=false;
   result.textContent=data.count+L(" 个插件已安装"," plugin(s) installed")+
    (data.enabled?L("，下次启动时加载。"," · enabled for next launch."):L("，当前停用。"," · currently disabled."));
   await showMods();
  }catch(e){$("addon-detail").textContent=problem(e);notify(problem(e));}
  finally{committing=false;$("addon-close").disabled=false;selection();render();}
 }
 async function cancel(){
  if(committing||$("addon-close").disabled)return;
  $("addon-close").disabled=true;
  try{
   if(job||preview)await call("cancelAddon");
   if(!job){preview=null;$("addon-dialog").close();}
  }catch(e){notify(problem(e));}
  finally{$("addon-close").disabled=false;}
 }
 function progress(percent){
  const p=$("addon-progress");
  if(!Number.isFinite(percent))return;
  p.value=Math.max(0,Math.min(100,percent));
  if((job==="pack"||job==="packFile"||job==="modFile")&&percent>=80&&percent<99){
   $("addon-detail").textContent=percent===80?L("正在校验模组包…","Verifying mod pack…"):L("正在补齐模组文件…","Installing missing mod files…");
   return;
  }
  $("addon-detail").textContent=percent>=99?L("正在校验文件…","Verifying files…"):
   L("正在下载","Downloading")+" · "+p.value+"%"+(job==="nr"?L(" · 中断后可续传"," · resumable"):"");
 }
 async function prepare(provider){
  if(job||preview||committing)return;
  const modelRequest=provider==="nr"||provider==="modelFile";
  if(modelRequest)++sequence;
  job=provider;render();
  $("mod-result").hidden=true;
  $("addon-title").textContent=modelRequest?"DLSS 5":L("准备模组","Preparing mods");
  $("addon-detail").textContent=provider.endsWith("File")?L("选择文件后将自动检查…","Choose a file to verify…"):L("正在连接下载源…","Connecting…");
  $("addon-close").textContent=L("取消","Cancel");
  $("addon-files").replaceChildren();$("addon-progress").removeAttribute("value");
  $("addon-progress").hidden=false;
  $("addon-risk").hidden=$("addon-enable").hidden=$("addon-park").hidden=true;
  const d=$("addon-dialog");
  openSheet(d.id);
  try{
   const result=await call("prepareAddon",{provider});
   if(result.cancelled){d.close();return;}
   if(result.pack){
    d.close();await showMods();
    const msg=$("mod-result");msg.hidden=false;
    msg.textContent=L("已补齐 "+result.added+" 个文件。新模组默认关闭，已有设置保留。",result.added+" files added. New mods are off. Existing settings preserved.");
    return;
   }
   if(!modelRequest){review(result);return;}
   d.close();
   if(!result.installed)throw Error("MODEL");
   setModel({route:result.route,status:"ready"});
   if(restriction())notify(L("模型已安装。","Model installed. ")+restriction());
   else await toggle(true);
  }catch(e){d.close();notify(problem(e,modelRequest));}
  finally{job="";render();}
 }
 function connect(){
  for(const k of [...Object.keys(providers),"coop"]){
   const b=node("button","link");
   b.id=k+"-keys";b.onclick=()=>editModKeys(k);
   $(k+"-install").before(b);
  }
  for(const k of ["wsfp","wspad"]){
   const button=node("button","link");button.id=k+"-keys";
   button.onclick=()=>editModKeys(k);$("ws-reset").parentElement.append(button);
  }
  $("ws-more").onclick=()=>{
   $("ws-options").hidden=!$("ws-options").hidden;
   $("ws-more").setAttribute("aria-expanded",String(!$("ws-options").hidden));
   refreshKeys();syncControls();
  };
  $("ws-menu").onchange=$("ws-action").onchange=()=>saveKeys(false);
  $("ws-reset").onclick=()=>saveKeys(true);
  void loadKeys();
  for(const key of Object.keys(providers))$(key+"-install").onclick=()=>chooseMod(key);
  for(const [id,provider] of Object.entries({"nr-import":"modelFile","nr-install":"nr","mod-import":"modFile","pack-import":"packFile","pack-get":"pack"}))
   $(id).onclick=()=>prepare(provider);
  $("vise-switch").onclick=async()=>{
   if($("vise-switch").disabled)return;
   toggling=true;render();
   try{await call("switchVise",{enable:viseState==="on"?"off":"on"});}
   catch(e){notify(problem(e));}
   finally{toggling=false;await showMods();render();}
  };
  $("coop-install").onclick=()=>openDesktop("coopFolder",$("coop-install"));
  for(const k of ["nr","vice","radio","housing","creator","vise","life","pocket","coop"]){
   const b=$(k+"-page");b.onclick=()=>openDesktop("link",b,k+"Source");
  }
  $("nr-refresh").onclick=inspect;
  $("nr-toggle").onclick=()=>toggle(!on());
  $("addon-enable").onclick=()=>install("enable");$("addon-park").onclick=()=>install("park");
  $("addon-close").onclick=cancel;
  $("addon-dialog").addEventListener("cancel",e=>{e.preventDefault();cancel();});
  native?.addEventListener("message",e=>{
   const m=e.data;
   if(job&&!preview&&m?.event==="addonProgress"&&pending.has(m.job))progress(m.percent);
  });
  render();
 }
 connect();
 return {render,inspect,route,reason,pluginLabel,syncMods,refreshKeys,loadKeys,editModKeys,problem};
})();
