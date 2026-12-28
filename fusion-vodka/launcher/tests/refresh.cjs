"use strict";
// node tests/refresh.cjs [old launcher/ directory]
// Exercise the actual UI. Hold the WebView bridge to reproduce overlapping
// window events deterministically, without hardware or a game installation.
const assert=require("node:assert/strict");
const path=require("node:path");
const {pathToFileURL}=require("node:url");
const {chromium}=require("playwright-core");
async function sample(browser,folder,baseline){
 const page=await browser.newPage();
 page.setDefaultTimeout(5000);
 const errors=[];
 page.on("pageerror",e=>errors.push(e.message));
 await page.addInitScript(()=>{
  const listeners=[];
  localStorage.setItem(location.pathname+":language","en");
  window.messages=[];
  window.held=[];
  window.restoreWindow=()=>{
   window.dispatchEvent(new Event("focus"));
   document.dispatchEvent(new Event("visibilitychange"));
   return window.pollState();
  };
  const interval=window.setInterval;
  window.setInterval=(fn,ms,...args)=>{
   if(ms===5000){window.pollState=fn;return 0;}
   return interval(fn,ms,...args);
  };
  window.chrome.webview={
   addEventListener(kind,fn){if(kind==="message")listeners.push(fn);},
   postMessage({ticket,op}){
    window.messages.push(op);
    const reply=(data,ok=true)=>listeners.forEach(fn=>fn({data:{ticket,data,ok,error:ok?"":"retry"}}));
    if(op==="open"||op==="state"){
     const snapshot={...state,engine:true,confirmed:true,config:{...preview,game:true},components:{bindings:{ready:true}}};
     window.held.push((ok,extra={})=>reply({...snapshot,...extra},ok));return;
    }
    queueMicrotask(()=>reply(op==="advanced"?{definitions:[],values:{},revision:"1"}:{status:"skipped"}));
   }
  };
 });
 await page.goto(pathToFileURL(path.join(folder,"index.html")).href);
 await page.evaluate(()=>{restoreWindow();});
 const counts=()=>page.evaluate(()=>messages.filter(op=>op==="open"||op==="state").length);
 const opening=await counts();
 await page.evaluate(()=>held.splice(0).forEach(fn=>fn(true)));
 await page.waitForFunction(()=>loaded);
 await page.evaluate(()=>{messages.length=0;restoreWindow();});
 await page.waitForFunction(()=>held.length>0);
 const restore=await counts();
 console.log(folder,"open:",opening,"state on simultaneous focus + visibility + timer:",restore);
 await page.evaluate(()=>held.splice(0).forEach(fn=>fn(true)));
 if(!baseline){
  assert.equal(opening,1);assert.equal(restore,1);
  await page.evaluate(()=>{window.dispatchEvent(new Event("focus"));});
  await page.waitForFunction(()=>held.length===1);
  await page.evaluate(()=>{refresh();});
  assert.equal(await page.evaluate(()=>held.length),2,"newer refresh must not be swallowed");
  await page.evaluate(()=>{held.pop()(true,{busy:true});held.pop()(true,{busy:false});});
  assert.equal(await page.evaluate(()=>state.busy),true,"late result replaced newer state");
  await page.reload();
  await page.evaluate(()=>{held.shift()(false);});
  await page.waitForFunction(()=>document.getElementById("progress").textContent.includes("retry"));
  await page.evaluate(()=>{restoreWindow();});
  assert.equal(await page.evaluate(()=>held.length),1,"retry must open again");
  await page.evaluate(()=>held.shift()(true));
  await page.waitForFunction(()=>loaded);
  assert.equal(await page.evaluate(()=>messages.filter(op=>op==="updateHealthy").length),1);
 }
 assert.deepEqual(errors,[]);
 await page.close();
}
(async()=>{
 const browser=await chromium.launch({channel:"msedge",headless:true});
 try{
  if(process.argv[2])await sample(browser,path.resolve(process.argv[2]),true);
  await sample(browser,path.resolve(__dirname,"../ui"),false);
 }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
