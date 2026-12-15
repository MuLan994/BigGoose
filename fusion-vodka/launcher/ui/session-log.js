"use strict";
// Keep the same 8,000-entry window as Vodka. Only the newest batch is
// mounted initially. Older rows are expanded on demand without losing place.
const sessionLog=(()=>{
 const limit=8000,chunk=180,problem=e=>e.level==="warn"||e.level==="error";
 let rows=[],matches=[],filter="all",cursor="",loading=false,failed=false;
 let poll,debounce,buffering=false,running=false,first=0,visible=0,query="",cleared=false,serial=0;
 const sourceText=s=>s==="shader"?"shader":s==="launcher"?"launcher":"game";
 const translated=(zh,en)=>localText(zh,en);
 const follows=()=>$("log-follow").checked;
 const atBottom=el=>el.scrollHeight-el.scrollTop-el.clientHeight<=4;
 function follow(yes){
  $("log-follow").checked=yes;
  $("log-latest").hidden=yes||!matches.length;
 }
 function counts(){
  const tally={all:rows.length,game:0,shader:0,launcher:0,problems:0};
  for(const r of rows){tally[r.source]++;if(problem(r))tally.problems++;}
  for(const b of $("log-filters").children){
   b.querySelector("span").textContent=tally[b.dataset.logFilter];
   b.setAttribute("aria-pressed",String(b.dataset.logFilter===filter));
  }
 }
 function describe(){
  const n=matches.length;
  $("log-count").textContent=failed?translated("读取失败，正在重试","Read failed. Retrying"):translated(n+" 条记录",n+" entries");
  $("log-clear").disabled=!rows.length||buffering;
  $("log-copy").disabled=!n;
  $("log-latest").hidden=follows()||!n;
  $("log-empty").hidden=!!n;
  $("log-empty").textContent=n?"":failed?translated("记录暂不可用","Temporarily unavailable"):rows.length?
   translated("没有匹配的记录","No matching entries"):cleared?
   translated("视图已清空，原日志已保留","View cleared. Log file retained."):loading?
   translated("正在读取日志…","Reading log…"):translated("暂无运行记录","No entries yet");
 }
 function match(r){
  return (filter==="all"||filter===r.source||filter==="problems"&&problem(r))&&(!query||r.search.includes(query));
 }
 function makeRow(r){
  const row=node("div","log-line "+r.level),message=node("span","log-text");
  row.dataset.entry=r.id;
  const badge=node("span","log-level",r.level==="error"?"!":r.level==="warn"?"⚠":"");
  if(problem(r))badge.title=r.level==="warn"?"WARN":"ERROR";
  row.append(node("time","",r.time),node("span","log-source",r.source),badge,message);
  const pos=query?r.text.toLowerCase().indexOf(query):-1;
  if(pos>=0)message.append(r.text.slice(0,pos),node("mark","",r.text.slice(pos,pos+query.length)),r.text.slice(pos+query.length));
  else message.textContent=r.text;
  return row;
 }
 function append(group,prepend=false){
  const f=document.createDocumentFragment();
  for(const r of group)f.append(makeRow(r));
  const body=$("log-rows");
  if(prepend)body.prepend(f);else body.append(f);
 }
 function earlier(){
  if(!first)return;
  const el=$("log-output"),before=el.scrollHeight,top=el.scrollTop,old=first;
  first=Math.max(0,first-chunk);
  append(matches.slice(first,old),true);$("log-more").hidden=!first;
  el.scrollTop=top+el.scrollHeight-before;follow(false);
 }
 function draw(){
  matches=rows.filter(match);
  const el=$("log-output"),end=follows();
  first=end?Math.max(0,matches.length-chunk):0;
  visible=end?matches.length:Math.min(matches.length,chunk);
  $("log-rows").replaceChildren();append(matches.slice(first,visible));
  $("log-more").hidden=!first;
  describe();el.scrollTop=end?el.scrollHeight:0;
 }
 function consume(batch){
  if(batch.reset){rows=[];cleared=false;}
  const added=batch.rows.map(r=>{
   const source=sourceText(r.source),time=r.time||"—",text=r.text||"",level=problem(r)?r.level:"info";
   return {id:++serial,source,time,text,level,search:(time+" "+source+" "+level+" "+text).toLowerCase()};
  });
  rows.push(...added);
  if(rows.length>limit)rows.splice(0,rows.length-limit);
  if(added.length)cleared=false;
  counts();
  if(batch.reset||!matches.length){draw();return;}
  const start=rows[0]?.id??0,old=matches.length;
  let expired=0;
  while(expired<old&&matches[expired].id<start)expired++;
  const incoming=added.filter(match);
  if(!expired&&!incoming.length){describe();return;}
  const el=$("log-output"),end=follows(),body=$("log-rows");
  if(expired){
   const top=el.scrollTop,h=el.scrollHeight;
   matches.splice(0,expired);
   for(let i=first;i<Math.min(expired,visible);i++)body.firstElementChild?.remove();
   first=Math.max(0,first-expired);visible=Math.max(0,visible-expired);
   if(!end)el.scrollTop=Math.max(0,top-(h-el.scrollHeight));
  }
  matches.push(...incoming);
  if(end){
   if(visible!==matches.length-incoming.length||incoming.length>=chunk){draw();return;}
   append(incoming);visible=matches.length;
   while(visible-first>chunk){body.firstElementChild.remove();first++;}
   el.scrollTop=el.scrollHeight;
  }else if(!visible){draw();return;}
  $("log-more").hidden=!first;describe();
 }
 function schedule(delay){
  clearTimeout(poll);if(running&&!document.hidden&&native)poll=setTimeout(read,delay);
 }
 async function read(){
  if(loading||!running||document.hidden||!native)return;
  loading=true;let more=false;
  try{
   const batch=await call("liveLog",{cursor});
   failed=false;buffering=more=!!batch.more;
   if(batch.rows.length||batch.reset)consume(batch);
   cursor=batch.cursor;
  }catch{failed=true;buffering=false;}
  finally{loading=false;describe();schedule(more?40:1600);}
 }
 function latest(){follow(true);draw();}
 function scroll(){
  if(!running)return;
  const el=$("log-output");
  if(!el.clientHeight)return;
  if(el.scrollTop<24&&first&&!atBottom(el)){earlier();return;}
  if(!follows()&&visible<matches.length&&el.scrollHeight-el.scrollTop-el.clientHeight<65){
   const next=Math.min(matches.length,visible+chunk);
   append(matches.slice(visible,next));visible=next;return;
  }
  follow(atBottom(el)&&visible===matches.length);
 }
 function clear(){
  rows=[];matches=[];cleared=true;counts();draw();
 }
 function filteredText(){
  return matches.map(r=>[r.time,r.source,r.level.toUpperCase(),r.text].join("  ")).join("\r\n");
 }
 async function action(button,op){
  button.disabled=true;
  try{
   if(!native)throw Error(translated("请用 Biggoose.exe 打开","Open Biggoose.exe"));
   if(op==="logCopy"){
    clearTimeout(debounce);const value=$("log-search").value.trim().toLowerCase();
    if(value!==query){query=value;draw();}
    if(!matches.length)return;
    const text=filteredText();
    // Prefer the native clipboard for WebView2 file origins. Large batches
    // can exceed the bridge serializer's message limit.
    if(text.length>900000)await navigator.clipboard.writeText(text);
    else await call(op,{text});
   }else await call(op);
   notify(op==="logCopy"?translated("已复制筛选结果","Matching entries copied"):translated("已复制诊断信息","Diagnostics copied"));
  }catch(e){notify(e.message);}
  finally{button.disabled=op==="logCopy"&&!matches.length;}
 }
 function connect(){
  for(const b of $("log-filters").children)b.onclick=()=>{filter=b.dataset.logFilter;counts();draw();};
  $("log-search").oninput=()=>{clearTimeout(debounce);debounce=setTimeout(()=>{query=$("log-search").value.trim().toLowerCase();draw();},95);};
  $("log-output").onscroll=scroll;
  $("log-more").onclick=earlier;$("log-latest").onclick=latest;
  $("log-follow").onchange=()=>{if(follows())latest();else follow(false);};
  $("log-clear").onclick=clear;
  $("log-copy").onclick=e=>action(e.currentTarget,"logCopy");
  $("copy-diagnostic").onclick=e=>action(e.currentTarget,"copyDiagnostic");
  $("log-folder").onclick=e=>openDesktop("logFolder",e.currentTarget);
  $("log-metrics").ontoggle=()=>{if($("log-metrics").open)drawTrend();};
  document.addEventListener("visibilitychange",()=>{if(document.hidden)clearTimeout(poll);else if(running)read();});
 }
 function start(){
  running=true;counts();
  if(follows()||!$("log-rows").childElementCount)draw();
  read();describe();
 }
 function stop(){running=false;clearTimeout(poll);}
 return {start,stop,connect,translate:describe};
})();
