"use strict";
function updateMachine(){
 const hw=state.hardware||{},gpu=state.adapter;
 const cpu=(hw.cpu||"").replace(/\((?:R|TM)\)/gi,"").replace(/^(?:\d+\w+ Gen )?(Intel Core|AMD Ryzen)\s*/i,(_,s)=>s.startsWith("AMD")?"Ryzen ":"")
  .replace(/\s+(?:\d+[- ]Core|CPU|Processor|with Radeon|@).*$/i,"").trim();
 const ram=hw.ram?hw.ram+" GiB":"—";
 $("home-cpu").textContent=cpu||"—";$("home-cpu").title=hw.cpu||"";
 $("home-ram").textContent=ram;$("home-gpu").title=gpu?.name||"";
 $("system-name").textContent=hw.os||"—";
 $("system-screen").textContent=state.screen||"—";
 $("system-cpu").textContent=[hw.cpu,hw.threads?hw.threads+localText(" 线程"," threads"):"",tr("系统内存")+" "+ram].filter(Boolean).join("  ·  ");
 $("system-gpu").textContent=gpu?gpu.name+"  ·  "+gpu.gib+" GiB  ·  "+displayOption("upscaler",value("display.upscaler")):tr("未识别显卡");
}
let statsData=null,readingStats=false;
async function readStats(force=false){
 if(readingStats)return;
 readingStats=true;
 if(force)paintStats();
 try{
  const reply=native?await call("stats",{stamp:force?"":statsData?.stamp||""}):{empty:true};
  if(!reply.unchanged)statsData=reply;
 }catch{statsData={unavailable:true};}
 finally{readingStats=false;if(page==="logs")paintStats();}
}
function paintStats(){
 const s=statsData||{},list=s.fps||[],L=localText;
 const metric=(v,unit="",decimals=1)=>Number.isFinite(v)?v.toFixed(decimals)+unit:"—";
 $("log-heading").textContent=state.busy?L("游戏运行中","Now playing"):L("最近一次运行","Last session");
 $("log-time").textContent=s.when?L("最后更新  ","Last update  ")+s.when:
  s.unavailable?L("暂时无法读取运行记录","Session data is temporarily unavailable"):
  statsData?L("游戏启动后将自动记录","Stats will appear once the game starts"):tr("读取中…");
 $("stat-fps").textContent=metric(list.at(-1)," FPS");
 $("stat-ms").textContent=metric(s.ms," ms");
 $("stat-tail").textContent="P95  "+metric(s.p95," ms")+"  ·  P99  "+metric(s.p99," ms");
 $("stat-memory").textContent=metric(s.used==null?null:s.used/1024," GiB",2);
 $("stat-budget").textContent=s.budget?L("可用预算 ","Budget ")+metric(s.budget/1024," GiB"):tr("专用显存")+"  "+$("vram").textContent;
 const excess=Number.isFinite(s.used)&&Number.isFinite(s.budget)&&s.budget>0?s.used-s.budget:0;
 $("stat-memory").classList.toggle("over-budget",excess>0);
 $("stat-pending").textContent=s.pending==null?"—":s.pending.toLocaleString(language);
 $("stat-speed").textContent=s.throughput!=null?metric(s.throughput,L(" 条/秒"," / s")):L("编译队列","Compile queue");
 $("stat-range").textContent=list.length?L("最低 ","Min ")+metric(Math.min(...list))+L("   ·   最高 ","   ·   Max ")+metric(Math.max(...list))+" FPS":"";
 $("stat-count").textContent=list.length?L("最近 "+list.length+" 组，每组约 5 秒","Last "+list.length+" intervals, about 5 s each"):"";
 $("stat-note").classList.toggle("over-budget",excess>0);
 $("stat-note").textContent=excess>0?
  L("最近一次显存采样超出预算 "+Math.ceil(excess)+" MiB，可先关闭帧生成对比。",
    "Last VRAM sample exceeded budget by "+Math.ceil(excess)+" MiB. Try turning off frame generation."):
  s.pending>0?L("包含管线编译时的画面","Includes pipeline compilation"):L("按游戏渲染帧统计","Based on rendered frames");
 $("stat-empty").hidden=list.length>0;
 $("stat-empty").textContent=s.unavailable?L("记录暂不可用","Temporarily unavailable"):L("等待首组帧率数据","Waiting for frame statistics");
 drawTrend();
}
function drawTrend(){
 const canvas=$("trend"),list=statsData?.fps||[];
 const w=canvas.clientWidth,h=canvas.clientHeight,dpr=window.devicePixelRatio||1;
 if(!w||!h)return;
 canvas.width=Math.round(w*dpr);canvas.height=Math.round(h*dpr);
 const c=canvas.getContext("2d");c.scale(dpr,dpr);
 const left=38,right=w-10,top=17,bottom=h-17;
 const scale=Math.max(30,Math.ceil(Math.max(0,...list)/15)*15);
 c.font='12px "Segoe UI", sans-serif';c.textAlign="right";c.textBaseline="middle";
 for(let i=0;i<=3;i++){
  const y=bottom-(bottom-top)*i/3;
  c.strokeStyle="#30374a";c.lineWidth=1;c.beginPath();c.moveTo(left,y);c.lineTo(right,y);c.stroke();
  c.fillStyle="#9caac4";c.fillText(String(Math.round(scale*i/3)),left-10,y);
 }
 if(!list.length)return;
 const x=i=>list.length===1?right:left+(right-left)*i/(list.length-1);
 const y=v=>bottom-(bottom-top)*v/scale;
 const line=new Path2D();list.forEach((v,i)=>i?line.lineTo(x(i),y(v)):line.moveTo(x(i),y(v)));
 const fill=new Path2D(line);fill.lineTo(right,bottom);fill.lineTo(x(0),bottom);fill.closePath();
 const gradient=c.createLinearGradient(0,top,0,bottom);
 gradient.addColorStop(0,"#74eaca48");gradient.addColorStop(1,"#74eaca00");
 c.fillStyle=gradient;c.fill(fill);c.strokeStyle="#81e9ce";c.lineWidth=2.5;c.lineJoin="round";c.stroke(line);
 c.beginPath();c.arc(right,y(list.at(-1)),4,0,Math.PI*2);c.fillStyle="#adffe4";c.fill();
}
window.addEventListener("DOMContentLoaded",()=>new ResizeObserver(drawTrend).observe($("trend")));
