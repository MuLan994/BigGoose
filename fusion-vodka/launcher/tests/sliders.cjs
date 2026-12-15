// Run with Node, playwright-core on the module path, and Edge installed.
// Uses the launcher preview in an isolated browser profile without a native bridge.
"use strict";
const assert=require("node:assert/strict");
const {pathToFileURL}=require("node:url");
const path=require("node:path");
const {chromium}=require("playwright-core");

async function exercise(page,language){
 await page.evaluate(code=>{
  setLanguage(code,false);
  document.querySelectorAll("dialog[open]").forEach(d=>d.close());
  show("display");
 },language);
 const bar=page.locator("#quality-range");
 await bar.scrollIntoViewIfNeeded();
 await bar.press("Home");
 await page.evaluate(()=>{window.saved=[];});
 const read=()=>bar.evaluate(el=>({
  index:el.valueAsNumber, fraction:+el.parentNode.style.getPropertyValue("--fraction"),
  width:el.getBoundingClientRect().width, focus:document.activeElement===el,
  preview:el.getAttribute("aria-valuetext"), text:el.closest(".step-range").querySelector("output").textContent,
  dragging:tracks.get($("quality")).dragging, saved:window.saved, config:value("display.mode")
 }));
 const {x,y,width,height}=await bar.boundingBox();
 const point=f=>[x+8+f*(width-16),y+height/2];
 await page.mouse.move(...point(0));
 await page.mouse.down();
 for(const f of [.12,.26,.46,.67,.76]){
  await page.mouse.move(...point(f));
  if(f===.46)await page.evaluate(()=>{fillForm();home();});
  const state=await read();
  assert.equal(state.width,width,"label moved the rail");
  assert.ok(state.focus&&state.dragging,"lost the active pointer preview");
  assert.ok(Math.abs(state.index/5-f)<.01&&Math.abs(state.fraction-f)<.01,"thumb and rail must follow the pointer");
  assert.equal(state.preview,state.text);
  assert.deepEqual(state.saved,[],"a drag must not save each intermediate setting");
 }
 await page.mouse.up();
 let state=await read();
 assert.equal(state.index,4);
 assert.equal(state.config,"ultra quality");
 assert.deepEqual(state.saved,["ultra quality"]);
 for(const [key,index] of [["ArrowRight",5],["ArrowLeft",4],["Home",0],["End",5]]){
  await bar.press(key);
  assert.equal((await read()).index,index);
 }
 const saved=(await read()).saved;
 await page.mouse.move(...point(1));await page.mouse.down();
 await page.mouse.move(...point(.3));await page.mouse.move(...point(1));await page.mouse.up();
 state=await read();
 assert.equal(state.dragging,false,"returning to the same stop may not emit change");
 assert.deepEqual(state.saved,saved);
 const cdp=await page.context().newCDPSession(page);
 async function touch(type,f){
  const [x,y]=point(f||0);
  await cdp.send("Input.dispatchTouchEvent",{type,touchPoints:f==null?[]:[{x,y}]});
 }
 await touch("touchStart",1);await touch("touchMove",.32);await touch("touchCancel");
 assert.equal((await read()).index,5);
 assert.deepEqual((await read()).saved,saved);
 await touch("touchStart",1);await touch("touchMove",.46);await touch("touchEnd");
 state=await read();
 assert.equal(state.index,2);
 assert.deepEqual(state.saved,[...saved,"balanced"]);
 await cdp.detach();
 console.log(language,"slider passed",width,"px");
}

(async()=>{
 const browser=await chromium.launch({channel:"msedge",headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1200,height:800},hasTouch:true});
  const errors=[];
  page.on("pageerror",err=>errors.push(err.message));
  await page.goto(pathToFileURL(path.resolve(__dirname,"../ui/index.html")).href);
  await page.evaluate(()=>{
   window.saved=[];
   $("quality").addEventListener("change",()=>window.saved.push($("quality").value));
  });
  for(const code of ["zh-CN","en"])await exercise(page,code);
  assert.deepEqual(errors,[]);
 }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
