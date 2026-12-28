"use strict";
// Translation is limited to UI copy. File names, log text and user input remain verbatim.
const strings={
"附图反馈":"Log + screenshot",
"GooseFG（实验版）":"GooseFG (Preview)","启动参数核验失败 · GooseFG 2×":"GooseFG 2× startup check failed.",

"内置帧生成器，无需额外下载":"Built in. No extra FG files.","仅支持 2×，需开启超分":"2× only. Requires upscaling.",
"当前显卡不支持 DLSS。":"DLSS is unavailable on this GPU.",
"日志筛选":"Log filters","筛选日志行":"Filter log lines","筛选日志行…":"Filter lines…","全部":"All","游戏":"Game","着色器":"Shaders","启动器":"Launcher","问题":"Problems","显示更早的记录":"Load earlier entries","自动滚动":"Auto-scroll","最新 ↓":"Latest ↓","复制":"Copy","清空":"Clear","仅清空当前视图，保留日志文件":"Clear the view only. Keep the log file.","复制诊断信息":"Copy diagnostics","打开日志文件夹":"Open log folder","运行记录":"Log entries","性能详情":"Performance details","复制当前筛选结果":"Copy matching entries",
"高级画面":"Advanced graphics","设备与启动":"Devices & startup",
"DLSS 插帧需要第三方扩展":"DLSS FG requires an extension","此显卡可选其他帧生成器":"Select another frame generator","DLSS · 先选择扩展":"DLSS · Select an extension",
"DLSS 扩展":"DLSS extensions","超分锐化":"Sharpening","DLSS 或 FSR 的锐化强度":"DLSS or FSR sharpening strength","第三方组件，默认关闭":"Third-party components, off by default","20 FPS":"20 FPS",
"运行日志":"Performance","按键映射":"Key bindings","本机配置":"System","处理器":"Processor","系统内存":"System RAM","最近一次运行":"Last session","基础帧率":"Base FPS","不含生成帧":"Excludes generated frames","平均帧时间":"Mean frame time","显存占用":"VRAM usage","待处理管线":"Pipelines pending","帧率趋势":"Frame rate","请重新核验":"Run checks again","最低 1024 MiB，修改需要管理员权限，仅用于此游戏。":"Minimum 1024 MiB. Changes require administrator access and apply only to this game.","请先修复运行组件。":"Repair runtime components first.","请将 NVIDIA 着色器堆设为至少 1024 MiB。":"Set the NVIDIA shader heap to at least 1024 MiB.",
"自动保存":"Auto-save","保存中…":"Saving…","已恢复上次画面设置。":"Restored previous graphics settings.","DLSS 帧生成后端":"DLSS frame generation backend","Streamline 组件缺失":"Streamline components missing","已随包提供 · 当前显卡不支持 DLSS 帧生成":"Bundled · DLSS frame generation is unavailable on this GPU","已选用 Streamline，启动时检测驱动支持":"Streamline selected · Driver checked at launch","组件已就绪 · 选择 DLSS 帧生成器时使用":"Bundled · Used for DLSS frame generation","自定义":"Custom","驱动默认":"Driver default","完成":"Done","已自动保存":"Saved automatically","键位将在修改后自动保存":"Bindings save automatically","保存失败，请检查键位":"Could not save. Check your bindings.",
"游戏启动后收起窗口":"Minimize on play","全屏启动":"Start fullscreen","确认画面改动":"Review graphics changes","恢复上次画面设置":"Previous settings","没有找到匹配项":"No matches","搜索设置和工具":"Search settings","返回":"Back",
"首次保存画面设置后可在这里恢复。":"Save a graphics change to make a backup.","当前画面设置与备份一致。":"These settings match the backup.","当前设备不支持上次设置，未作更改。":"Previous settings are unavailable on this device.",
"启用 MVFG 后可调整拖影抑制。":"Enable MVFG to adjust ghost reduction.","选择 FSR 超分后可调整版本。":"Choose FSR to change its version.",
"启动期间配置有变动，请重新启动。":"Settings changed during startup. Try again.","核验期间配置有变动，请重新启动。":"Settings changed during checks. Try again.","游戏目录由环境变量 LARP_GAME_DIR 指定。":"The game folder is set by LARP_GAME_DIR.","所选目录缺少非空的游戏主程序。":"The selected folder has no valid game executable.","当前 INI 不支持目录名包含 ; 或 #。":"This INI cannot store folder names containing a semicolon or #.","缺少组件版本清单，请恢复配套发行文件。":"Package manifest missing. Restore the complete package.","组件清单格式错误。":"Invalid package manifest.","内核或着色器清单不完整。":"Incomplete runtime or shader manifest.","找不到 config/fusion.ini。":"Missing config/fusion.ini.","清单没有可核对的明确文件。":"No individual files listed.","没有待保存的设置。":"No changes to save.","画面选项无效。":"Invalid graphics option.","配置缺少相应字段，请用文本编辑器补充。":"A setting is missing from the INI.",
"game_scarlett_master.exe 文件头无效。":"Invalid game_scarlett_master.exe header.",
"正在查找或复制，请稍候。":"Reading or copying files. Please wait.","请在游戏退出后查找数据。":"Exit the game to search for data.","请等待查找完成并退出游戏。":"Wait for the search to finish and close the game.","已有启动任务。":"Launch already in progress.","游戏已在运行。":"Game already running.","配置已在窗口外修改。请刷新配置后重试。":"Settings changed in another app. Refresh and try again.","帧生成倍率会自动匹配可用的生成器":"Selecting a rate picks a compatible generator","主导航":"Navigation","游戏":"Game","启动台":"Home","画面与性能":"Graphics","模组":"Mods","工具":"Tools","数据迁移":"Import data",
"异步 · 优先流畅":"Async","同步等待 · 排查闪块":"Wait for shaders","沿用游戏":"Game settings","原始":"Full","降低一级":"−1 mip","降低两级":"−2 mips","关闭":"Off","开启":"On","增强":"Boost","原生":"Native","超高质量":"Ultra quality","质量":"Quality","平衡":"Balanced","性能":"Performance","超性能":"Ultra performance",
"窗口未收到运行时回复，请重试。":"The launcher timed out. Try again.","默认":"Default","HTML 预览":"Preview","核验中":"Checking","进程运行中":"Running","需要处理":"Action needed","等待确认":"Confirm setup","可启动":"Ready","未识别显卡":"Unknown GPU","尚未指定":"No folder selected","下次启用":"Next launch","查找中…":"Searching…","查找旧数据":"Find data","启动前请先完成核验":"Complete setup before playing","WorldSmith 已开启 · F4":"WorldSmith enabled · F4","游戏内   F9 性能显示   /   F10 设置":"In game   F9 Performance   /   F10 Settings",
"正在核验本机环境…":"Checking your PC…","使用 Biggoose.exe 进行本机核验":"Open Biggoose.exe to check this PC","正在检查…":"Checking…","等待桌面启动器":"Waiting for launcher","全部就绪":"Ready to play","请处理标记的项目后重新核验":"Review the highlighted items and check again","未配置":"Unset","缺少所需超分组件，请恢复完整安装包。":"Upscaler missing. Restore the complete package.",
"已填入推荐值，保存后用于下次启动。":"Save the recommended settings for the next launch.","已使用这组推荐值。":"Already using these settings.","减少启动编译，首次遇到新场景可能卡顿":"Faster startup, but new scenes may stutter","额外预取会增加后台编译开销":"Prefetching adds background CPU work","游戏运行中":"Game running","启动游戏":"Play","请先保存或撤销画面设置。":"Save or discard graphics changes first.","离开此页会放弃尚未保存的修改，继续吗？":"Discard unsaved changes and leave this page?","画面参数":"Graphics settings","快捷画面设置":"Quick settings","已应用到本次预览。":"Applied to preview.","请双击 Biggoose.exe 使用此功能。":"Open Biggoose.exe to use this feature.","画面设置已保存。":"Graphics settings saved.","游戏进程已启动。":"Game started.","当前窗口无法记住本机设置。":"Could not save preferences.","无法记住核验状态，下次启动将重新核验。":"Could not save setup status. Setup will run again.","已选择 FSR，保存后用于下次启动。":"FSR selected. Save for the next launch.",
"未找到同一游戏的其他存档。":"No other saves found for this title.","未找到兼容的管线记录。":"No compatible pipeline data found.","复制存档":"Copy saves","合并管线":"Merge pipelines","复制这份存档？":"Copy these saves?","合并这些渲染管线？":"Merge these pipelines?","将备份并替换对应的本地存档目录。游戏设置和源存档保持不变。":"The local save folder will be backed up and replaced. Settings and source files stay intact.","按记录去重合并，并备份原有索引。驱动专用缓存不会复制。":"Back up the index and merge unique records. Driver-specific files stay on the source PC.","收起":"Show less","请打开 Biggoose.exe 查找本机数据。":"Open Biggoose.exe to search this PC.","等待选择目录…":"Waiting for a folder…","后台查找旧版管线和存档，可继续使用启动器。":"Searching for saves and pipelines in the background.","手动选择":"Select folder","正在查找本机数据":"Searching this PC","已取消选择。":"Selection canceled.","存档与管线来源":"Save and pipeline sources","没有需要合并的新记录。":"No new records found.","未修改":"No changes","请在桌面启动器中编辑键位。":"Open the desktop launcher to edit controls.","配置未包含可编辑的键位。":"No editable bindings found.","键鼠映射已保存。":"Bindings saved.","请在桌面启动器中打开链接。":"Open links in the desktop launcher.","已复制分享链接。":"Link copied.","请在桌面启动器中使用。":"Open the desktop launcher.","使用桌面启动器管理本机模组。":"Manage mods in the desktop launcher.","环境变量已禁用外部模组。":"External mods disabled by environment.","尚未发现外部模组。内置模组使用上方开关。":"No external mods detected. Use the switch above for WorldSmith.","停用":"Disable","启用":"Enable",
"DLSS 帧生成需要 RTX 40 / 50 系列":"DLSS frame generation requires RTX 40 / 50","与超分方式独立选择":"Independent of upscaling","当前配置不可用，请重新选择":"Choose a supported option","选择帧生成器后可设置倍率":"Select a generator to choose a multiplier","运动矢量插帧，高倍率会增加负载和延迟":"Higher rates add GPU work and latency","非 Arc 显卡最高 2×":"Up to 2× on non-Arc GPUs","跨显卡 2×，与超分方案独立":"2× across GPU brands","以驱动上报的实际倍率为准":"Actual rate depends on the driver","请重新选择帧生成器":"Choose a generator","当前使用驱动默认值":"Driver default","当前为自定义驱动值":"Custom driver profile","驱动设置已保存，下次启动游戏生效。":"Profile saved for next launch.",
"检测中":"Checking","最小化":"Minimize","显卡":"Graphics card","专用显存":"Dedicated VRAM","缓存与存档":"Cache & saves","单人模组":"Single-player mod","当前显卡建议使用 FSR 超分。":"FSR is recommended for this GPU.","调整设置 →":"Adjust →","从旧版 Biggoose、LARP 或 Vodka 复制数据":"Import from Biggoose, LARP or Vodka","重新查找":"Search again","自动查找本机数据":"Search this PC","选择旧目录":"Browse","导入备份":"Backups","确认复制后，原有数据会保存在 migration-backups 目录。":"Your previous files are saved in migration-backups before replacement.","打开备份目录 ↗":"Open backups ↗","游戏存档":"Game saves","渲染管线":"Render pipelines","仅合并兼容的管线记录和绘制历史。驱动相关缓存会由本机重新生成。":"Compatible pipeline records and draw history are merged. Driver caches are rebuilt locally.",
"百度网盘":"Baidu Drive","夸克网盘":"Quark Drive","游戏本体下载":"Game download","关注作者":"Follow Biggoose","抖音":"Douyin","B站":"Bilibili","导出运行日志":"Export log","已导出运行日志。":"Log exported.","退出启动器":"Exit launcher","进入启动台 →":"Continue →","调整设置":"Adjust settings","核验中…":"Checking…","正在查找管线和存档…":"Searching for pipelines and saves…","查找未完成，请重新查找":"Search incomplete. Try again.","请先完成启动核验。":"Complete launch checks first.","检查游戏文件与运行环境，自动查找旧存档和管线缓存。":"Check game files and components, then find previous saves and pipeline caches.",
"单人游戏内菜单 · worldsmith by worldsmithh":"Solo menu · worldsmith by worldsmithh","启用单人模组":"Enable single-player mod","开启后每次启动游戏都会加载，直到手动关闭。":"Loads every time you start the game until you turn it off.","菜单语言":"Menu language","保留原设置":"Keep","跟随启动器":"Launcher","菜单位置":"Menu position","左上角":"Top left","右上角":"Top right","左下角":"Bottom left","右下角":"Bottom right","菜单快捷键":"Menu shortcuts","恢复 F4 / F3":"Reset F4 / F3","打开或关闭菜单":"Toggle menu","移动选项":"Navigate","确认 / 返回":"Select / Back","执行提示操作":"Prompt action","上方为默认快捷键。模组会保存应用后的菜单偏好。":"Default shortcuts shown. WorldSmith saves applied preferences.","外部模组":"External mods","刷新":"Refresh","打开模组目录 ↗":"Open mods folder ↗",
"渲染与预取":"Rendering & prefetch","自动保存，下次启动生效":"Auto-saved for next launch","绘制指令录制线程":"Recording threads","建议按 CPU 自动分配，增加线程可能加重争用":"Extra threads may increase contention","自动分配":"Automatic","5 · 原始值":"5 · Original","管线编译策略":"Pipeline compilation","智能编译 · 参考绘制历史":"Smart · Draw history","完整编译 · 保留全部遮罩预测":"Full · All mask predictions","保留基础管线和阴影，首次遇到新遮罩可能短暂停顿":"Keeps base pipelines and shadows. New masks may briefly stall.","启动可能更久，优先减少新场景的等待":"Longer startup, fewer waits in new scenes","预取关联管线":"Related pipelines","预取关联与转场管线":"Related and scene transitions","按需编译 · 回放绘制历史":"On demand with draw history","游戏内帧率":"FPS overlay","F9 切换。精简模式仅显示顶部真实帧率，详细模式包含输出帧率":"F9 cycles views. Mini shows real FPS at the top. Full also shows output FPS.","精简":"Mini","详细":"Full","MVFG 拖影抑制":"MVFG ghost reduction","数值越高，对运动区域的检查越严格":"Higher values check motion more strictly","FSR 超分版本":"FSR upscaler version","运行库未提供指定版本时自动选择":"Automatic fallback if unavailable","自动选择":"Automatic","本机设置":"Device settings","采用显卡推荐":"Use GPU defaults","推荐依据":"Detected GPU","等待检测显卡":"Detecting GPU","PlayStation 手柄通道":"PlayStation input","下次启动时使用":"Applies on next launch","自动":"Auto","原生 HID":"HID","NVIDIA 着色器堆":"NVIDIA shader heap","读取中…":"Reading…","仅对此内核生效。修改需要管理员权限，下次启动游戏生效。":"Applies to this runtime at next launch. Changes require administrator permission.","着色器堆容量":"Shader heap size","应用":"Apply","编辑键鼠映射":"Keyboard & mouse","打开 INI":"Open INI",
"全部设置 →":"All settings →","输出分辨率":"Output resolution","游戏窗口的输出尺寸":"Game window size","超分方式":"Upscaler","可与下面的帧生成方式独立选择":"Independent of frame generation","渲染质量":"Render quality","内部渲染分辨率相对输出的比例":"Internal resolution relative to output","基础帧率上限":"Base FPS cap","游戏渲染目标，不含生成帧":"Excludes generated frames","帧生成器":"Frame generator","帧生成":"Frame generation","实际可用倍率由显卡和驱动决定":"Rates depend on your GPU and driver","纹理细节":"Texture detail","降低纹理层级可以减少显存占用":"Lower mip levels reduce VRAM usage","降低渲染队列延迟，增强模式会增加功耗":"Reduces latency. Boost uses more power","远景细节距离":"Object detail distance","降低远处物体的细节距离，保留镜头视角":"Reduce distant detail without changing FOV","纹理流送预算":"Texture streaming budget","适用于低于 10 GiB 且未指定固定预算的显卡":"For GPUs below 10 GiB with no fixed budget","遮罩变体编译":"Mask shader compilation","光源附近闪块时可试同步等待，首次编译可能卡顿":"Waiting may reduce flicker but cause stutters","有未保存的修改":"Unsaved changes","撤销修改":"Revert","保存画面设置":"Save settings","启动操作":"Launch actions","正在读取配置":"Reading settings","启动核验":"Launch checks","选择语言":"Choose language","下一步 →":"Next →","关闭核验":"Close checks","✓ 语言":"✓ Language","欢迎使用 Biggoose":"Welcome to Biggoose","正在核验…":"Checking…","重新核验":"Check again","游戏目录与文件":"Game folder and files","选择目录":"Browse","内核与随包组件":"Bundled runtime and libraries","画面设置":"Graphics","导入旧数据":"Import data","完成核验":"Finish","关闭键位编辑":"Close editor","搜索动作或按键":"Search actions or keys","恢复默认键位":"Restore defaults","点输入框后直接按键，也可以输入键名。多个键用英文逗号分开，留空可解除绑定。":"Press a key or type its name. Separate keys with commas. Clear a field to unbind.","保存键位":"Save bindings","确认复制":"Confirm copy","取消复制":"Cancel copy","取消":"Cancel",
"随包内核、着色器和当前运行组件已就绪":"Bundled runtime, shaders and selected libraries are ready.","配置、缓存、存档和日志目录均可写入":"Config, cache, saves and logs are writable.","找不到非空的 game_scarlett_master.exe。":"game_scarlett_master.exe is missing or empty.","已找到主程序。缺少布局清单，其他文件未核对。":"Executable found. Layout missing, remaining files unchecked.","MicrosoftGame.Config 中的 TitleId 无效。":"Invalid TitleId in MicrosoftGame.Config.","内核需要 CPU 和系统支持 AVX2。":"The CPU and OS must support AVX2.","当前显卡或帧生成器不支持此倍率，请调整画面设置。":"This multiplier is not supported. Change graphics settings.","配置解析超时，请重试。":"Settings check timed out. Try again.","无法访问 NVIDIA 驱动配置。":"NVIDIA profile unavailable.","请先退出游戏。":"Close the game first.","驱动未保存所选容量。":"The driver did not save the requested value.","NVIDIA 驱动配置查询超时。":"NVIDIA profile timed out.","无法读取着色器堆设置。":"Cannot read the shader heap."
};
for(const [key,zh] of Object.entries(actions))strings[zh]=key.replace(/([a-z])([A-Z])/g,"$1 $2");
const languageKey=location.pathname+":language";
let language="zh-CN",languageChosen=false;
function savedLanguage(){
 try{const v=localStorage.getItem(languageKey);return ["zh-CN","en"].includes(v)?v:null;}catch{return null;}
}
function tr(s){
 if(language!=="en")return s;
 if(strings[s])return strings[s];
 return s.replace(/^基础上限 (.+?)\s+\/\s+帧生成 (.*)$/,(_,cap,fg)=>"Base "+cap+"   /   FG "+(strings[fg]||fg))
  .replace("（按专用显存最大的显卡推荐）"," (largest dedicated VRAM)").replace("（环境变量指定）"," (environment override)")
  .replace(/^发现 (\d+) 处$/,"$1 found").replace(/^查看其余 (\d+) 处$/,"Show $1 more")
  .replace(/^存档 (\d+) 处/,"Saves $1").replace("请先确认游戏目录以匹配存档","Select a game folder to match saves")
  .replace(/管线 (\d+) 处/,"Pipelines $1").replace("启动游戏时已停止查找","Search stopped on launch")
  .replace("搜索未覆盖所有目录，可手动选择","Partial search. Use Browse for more locations")
  .replace(/^(\d+) 处$/,"$1 sources").replace(" 个文件 ·"," files ·").replace(" · 保存时创建"," · Created on save")
  .replace(/^已修改 (\d+) 项/,"Changes $1").replace(/^手柄 /,"Controller ").replace(/^(\d+) 线程/,"$1 threads")
  .replace(" · 组件缺失"," · Missing").replace("已启用 ·","Enabled ·").replace("已停用 ·","Disabled ·")
  .replace("已集成，外部文件将跳过","Built in, external copy skipped").replace("同时存在启用和停用文件","Duplicate mod").replace("同名文件优先从外部目录加载","External copy has priority")
  .replace("当前值 ","Current setting ").replace("缓存盘剩余 ","Free space ").replace("GiB，建议保留 20 GiB。","GiB. 20 GiB recommended.")
  .replace(/已核对 (\d+) 个清单文件，均存在且非空。/,"All $1 listed files are present and nonempty.")
  .replace(/已核对 (\d+) 个文件，其中 (\d+) 个缺失或为空：/,"Checked $1 files. Missing or empty ($2) — ")
  .replace(/另有 (\d+) 组未逐项核对。/,"$1 groups not individually checked.").replace("核验失败 ·","Check failed ·")
  .replace("缺少或为空 ·","Missing or empty ·").replace("游戏目录检查失败 ·","Folder check failed ·").replace("写入检查失败 ·","Write test failed ·")
  .replace("组件版本不匹配或文件损坏 ·","Damaged or mismatched file ·").replace("请检查内核版本与配置文件。","Check the runtime version and configuration.")
  .replace(/正在校验和复制(存档|管线)，请勿退出启动器…/,"Verifying and copying files. Keep the launcher open…")
  .replace("已复制 ","Copied ").replace(" 个存档文件"," saves").replace(" 条管线与着色器记录"," pipeline and shader records")
  .replace(" · 备份位置 "," · Backup ").replace("复制未完成 · ","Copy failed · ");
}
const sourceText=new WeakMap(),attributes=new Map();
function translateText(text){
 const parent=text.parentElement;
 if(!parent||parent.closest("#log-rows,#check-path,#copy-source,#key-file,#save-list small,#cache-list small,#mods-list strong,#addon-files,#update-notes,script,style"))return;
 const old=sourceText.get(text);
 const source=old&&old.rendered===text.data?old.source:text.data;
 if(!/[\u4e00-\u9fff]/.test(source))return;
 const key=source.trim();
 const translated=language==="en"&&key==="关闭"&&parent.matches("button:not([role=radio])")?"Close":tr(key);
 const rendered=source.replace(key,()=>translated);
 sourceText.set(text,{source,rendered});
 if(text.data!==rendered)text.data=rendered;
}
function translateTree(root){
 if(root.nodeType===3){translateText(root);return;}
 const walker=document.createTreeWalker(root,NodeFilter.SHOW_TEXT);
 while(walker.nextNode())translateText(walker.currentNode);
}
const updates=new MutationObserver(changes=>{
 for(const change of changes){
  if(change.type==="characterData")translateText(change.target);
  else for(const n of change.addedNodes)translateTree(n);
 }
});
function setLanguage(code,remember){
 language=code==="en"?"en":"zh-CN";
 if(remember){
  languageChosen=true;
  try{localStorage.setItem(languageKey,language);}catch{notify("当前窗口无法记住本机设置。");}
 }else languageChosen=languageChosen||!!savedLanguage();
 document.documentElement.lang=language;
 $("language").value=$("first-language").value=$("update-language").value=language;
 updates.disconnect();
 if(!attributes.size){
  for(const el of document.querySelectorAll("[title],[aria-label],[placeholder]")){
   const props={};
   for(const k of ["title","aria-label","placeholder"])if(el.hasAttribute(k))props[k]=el.getAttribute(k);
   attributes.set(el,props);
  }
 }
 for(const [el,props] of attributes)for(const [key,value] of Object.entries(props))
  el.setAttribute(key,language==="en"&&value==="关闭"?"Close":tr(value));
 syncControls();translateTree(document.body);
 if(typeof refreshTransferLanguage==="function")refreshTransferLanguage();
 if(typeof renderDeviceOptions==="function"&&page==="display")renderDeviceOptions();
 if(typeof refreshAdvancedLanguage==="function")refreshAdvancedLanguage();
 if(typeof refreshKeyLanguage==="function")refreshKeyLanguage();
 if(typeof addons!=="undefined"){
  addons.render();
  if(loaded&&native&&remember){
   void call("modLocale").catch(()=>notify(localText("无法同步模组语言，请检查目录权限。","Could not sync mod language. Check folder permissions.")));
   if(page==="trainer")void showMods();
  }
 }
 if(loaded)home();
 if(page==="logs"){paintStats();sessionLog.translate();}
 if(language==="en")updates.observe(document.body,{subtree:true,childList:true,characterData:true});
}
