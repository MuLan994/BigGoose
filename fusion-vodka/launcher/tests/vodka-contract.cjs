// Verify our settings against the local core. To inspect a new Vodka source
// tree, pass its directory. --record is only for an already reviewed release.
const fs=require("node:fs"),path=require("node:path"),crypto=require("node:crypto");
const proj=path.resolve(__dirname,"../..");
const source=process.argv[2]?path.resolve(process.argv[2]):null;
const baseline=path.join(__dirname,"vodka-contract.json");
const get=(root,file)=>fs.readFileSync(path.resolve(root,file),"utf8").replace(/\r\n/g,"\n");
const internal=f=>get(proj,"launcher/"+f);
const all=(s,re)=>Array.from(s.matchAll(re),m=>m[1]).sort();
const settings=base=>all(get(base,"crates/larp-game/src/settings.rs"),/^\s*(?:key: |untested\()"(\w+)"/gm);
const unique=a=>[...new Set(a)].sort();
const core=settings(path.join(proj,"upstream"));
const extra=all(internal("Advanced.cs"),/new Field\("(\w+)"/g);
const quick={resolution:"display.resolution",upscaler:"display.upscaler",upscaler_mode:"display.mode",upscaler_sharpening:"display.sharpening",frame_rate:"frame.base_fps",reflex:"frame.reflex",frame_generator:"frame.generator",frame_generation:"frame.generation",texture_detail:"memory.texture_detail"};
const host=internal("Launcher.cs"),ui=internal("ui/app.js");
for(const [key,setting] of Object.entries(quick))if(!host.includes('"'+setting+'"')||!ui.includes('key:"'+setting+'"'))throw Error("Missing quick setting "+key);
const bound=[...Object.keys(quick),...extra].sort();
if(JSON.stringify(bound)!==JSON.stringify(core)||unique(bound).length!==bound.length)throw Error("Mismatch in game settings: "+JSON.stringify({missing:core.filter(k=>!bound.includes(k)),extra:bound.filter(k=>!core.includes(k))}));
function report(tree){
 const ctrl=get(tree,"launcher/src/controls.ts"),bind=get(tree,"launcher/src/pages/settings/bindings.ts");
 const section=(s,a,b)=>{const start=s.indexOf(a),end=s.indexOf(b,start+1);if(start<0||end<0)throw Error("Inspect upstream schema: "+a);return s.slice(start,end)};
 const files={};
 const scan=dir=>{
  for(const f of fs.readdirSync(path.join(tree,dir),{withFileTypes:true})){
   if([".git","target","node_modules","dist","build"].includes(f.name))continue;
   const id=dir+"/"+f.name;
   if(f.isDirectory())scan(id);
   else if(f.isFile()&&/\.(?:ts|rs|css|json|html|toml|ps1|md|hlsl|sh|ini|js|mjs|lock)$/.test(f.name))
    files[id]=crypto.createHash("sha256").update(get(tree,id)).digest("hex");
  }
 };
 for(const dir of ["launcher","apps","crates","scripts","shaders","linux"])scan(dir);
 return {version:JSON.parse(get(tree,"launcher/package.json")).version,settings:settings(tree),
  tabs:all(section(ctrl,"export const settingsTabs","export interface KeybindActionMeta"),/id: '(\w+)'/g),
  launch:all(section(ctrl,"export const pathFields","export const settingsTabs"),/key: '(\w+)'/g),
  keys:all(section(bind,"export const defaultKeys","export function bindingChanged"),/(\w+): \[/g),
  preferences:all(section(bind,"export const bindingDefaults","export const defaultKeys").split("= {")[1],/(\w+): [^,\n]+/g),
  commands:all(section(get(tree,"launcher/src-tauri/src/main.rs"),"tauri::generate_handler![","])"),/^\s+([\w:]+),/gm),files};
}
if(source&&process.argv[3]==="--record")fs.writeFileSync(baseline,JSON.stringify(report(source),null,2)+"\n");
const prev=JSON.parse(fs.readFileSync(baseline,"utf8"));
for(const key of prev.settings)if(!core.includes(key))throw Error("Upstream setting absent: "+key);
console.log("Biggoose "+core.length+" settings, "+extra.length+" advanced. Vodka "+prev.version+" baseline: "+Object.keys(prev.files).length+" source files.");
if(source){
 const next=report(source);let count=0;
 for(const section of Object.keys(prev)){
  let a=prev[section],b=next[section];
  if(Array.isArray(a)){a=Object.fromEntries(a.map(x=>[x,1]));b=Object.fromEntries(b.map(x=>[x,1]));}
  if(typeof a==="string"){if(a!==b){console.log(section,a,"->",b);count++}continue;}
  for(const key of unique([...Object.keys(a),...Object.keys(b)]))if(a[key]!==b[key]){
   console.log(section,!a[key]?"+":!b[key]?"-":"~",key);count++;
  }
 }
 if(count){console.error(count+" differences. Review before updating the baseline.");process.exitCode=1;}
}