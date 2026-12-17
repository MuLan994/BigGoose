const assert=require("node:assert/strict");
const summarize=require("./metrics.js");
const pacing="Biggoose pacing v1 ms=5000 startup=0 mvfg=409 fsr=0 calls=525 discarded=34";
const counters=summarize({samples:pacing});
assert.ok(counters.rows.some(([key,value])=>key==="MVFG 生成帧速率"&&value==="81.8 帧/秒 · 未扣除丢帧"));
assert.ok(counters.rows.some(([k,v])=>v.includes("5.0 s · Present 525 次 · 队列丢弃 34 次")));
assert.equal(counters.cards[0][1],"—");
assert.equal(summarize({samples:pacing.replace("startup=0","startup=1")}).rows.length,0);
assert.equal(summarize({samples:pacing+"\nBiggoose pacing v1 ms=5000 startup=0 mvfg=0 fsr=0 calls=0 discarded=0"}).rows.length,0);
assert.ok(summarize({samples:pacing.replace("mvfg=409 fsr=0","mvfg=0 fsr=120")}).rows.some(r=>r[0]==="FSR 生成帧速率"&&r[1].startsWith("24.0 ")));
const gooseSamples=pacing.replace("mvfg=409","mvfg=0")+" goosefg=150";
const gooseRows=summarize({samples:gooseSamples}).rows;
assert.ok(gooseRows.some(([key,value])=>key==="GooseFG 生成帧速率"&&value==="30.0 帧/秒 · 未扣除丢帧"));
assert.ok(!gooseRows.some(([key])=>key.includes("MVFG")));
assert.ok(summarize({samples:"GooseFG sample generated_per_second=18.25 failed=0"}).rows.some(([key])=>key==="GooseFG 生成帧速率"));
assert.equal(summarize({samples:gooseSamples.replace("startup=0","startup=1")}).rows.length,0);
assert.equal(summarize({samples:gooseSamples.replace("goosefg=150","goosefg=bad")}).rows.length,0);
const psoBatch='pipelines: bulk throughput elapsed_ms=15020 finished=62 waiting=87455 per_second=4.1278 workers=12 slots=10 busy=10 loaded=20 compiled=42 skipped=0 shader_hits=220 shader_misses=15 translation_ms=2999 driver_make_ms=12345 writer_wait_ms=0';
const compileScreen=summarize({samples:psoBatch+"\nBiggoose timing v1 batch=65 part=1/1 startup=1 us=[33333]"});
assert.deepEqual(compileScreen.cards.map(c=>c[1]),["87,455","4.1 / s","—","10 / 12"]);
assert.ok(compileScreen.rows.some(r=>r[1]==="42 / 20"));
assert.equal(summarize({samples:psoBatch+"\npipelines: startup queue drained"}).cards[0][0],"基础帧率");
const test=summarize({
 startup:"Fusion / Vodka abc | profile D:\\test\\fusion-performance.ini\nframe generation by DLSS at the start, 1 generated to each frame (2x; asked 4x)",
 samples:[
  "times between presents over 120 frames: shortest 3.0 ms, median 15.8, 95th percentile 20.5, 99th 33.2, longest 90.0; total interval 2000000 us",
  "card memory summary ram_mb=4096 card_mb=5120 budget_mb=6656 window_refused=0 refused=81",
  "hitch: frame interval exceeded threshold dt_ms=100.0 thin_wait_ms=97.0 pso_wait_ms=0.8",
  "hitch: frame interval exceeded threshold dt_ms=101.0 thin_wait_ms=97.0 pso_wait_ms=0.8",
  "shader replacements refused=77",
  "times between presents over 120 frames: shortest 1.0 ms, median 0.0, 95th percentile 0.0, 99th 0.0, longest 0.0; total interval 0 us"
 ].join("\n")
});
assert.deepEqual(test.cards.map(c=>c[1]),["60.0 FPS","20.5 ms","5.00 GiB","1 次"]);
assert.equal(test.source,"abc · fusion-performance.ini");
assert.ok(test.rows.some(r=>r[1]==="0 次"));
assert.ok(test.rows.some(r=>r[1]==="DLSS 2× · 请求 4×"));
assert.ok(test.rows.some(r=>r[1].includes("有管线等待 1 次")&&r[1].includes("80% 的有 1 次")));
assert.ok(summarize({}).cards.every(c=>c[1]==="—"));
assert.equal(summarize({tail:"shader replacements refused=77"}).rows.length,0);
const load=summarize({startup:'selected hardware adapter name="Graphics 1"\nupscaler versions 3.1.6, 2.3.4; frame generation versions 3.1.6',
 samples:'larp_gpu::host: 40.0 fps, 8 draws/frame; dropped per frame: 0 without a host pipeline (1960 being made)\nFSR: the title\'s upscaler context made runs="3.1.6"'});
assert.ok(load.rows.some(r=>r[1]==="8 · 正在处理的管线 1960"));
assert.ok(load.rows.some(r=>r[1]==="3.1.6, 2.3.4 · 已选 3.1.6"));
assert.ok(load.rows.some(r=>r[1]==="Graphics 1"));
console.log("Frame timing, memory windows, hitch correlation and empty-log checks passed.");

assert.ok(summarize({startup:"Biggoose trainer: started"}).rows.some(r=>r[0]==="WorldSmith"&&r[1].includes("F4")));

assert.ok(summarize({startup:"frame generation by MVFG at the start, 5 generated to each frame (6x)"}).rows.some(r=>r[1]==="MVFG 6×"));
const gooseSettings="LARP_FRAME_GENERATOR=goosefg\nLARP_FRAME_GENERATION=2x\n";
for(const [status,label] of [
 ["frame generation by GooseFG available","GooseFG 2× · 请求值"],
 ["frame generation by GooseFG not there","GooseFG 2× · 初始化失败"],
 ["GooseFG frame generation: on, 1 generated to each frame of the title (2x)","GooseFG 2×"]
])assert.ok(summarize({startup:gooseSettings+status}).rows.some(r=>r[1]===label));
assert.ok(summarize({startup:"LARP_FRAME_GENERATOR=xess\nLARP_FRAME_GENERATION=2x\nframe generation off at the start"}).rows.some(r=>r[1]==="XeSS 2× · 请求值"));

// Chronological individual intervals are separate from legacy summaries and
// advertised frame-generation multipliers. Build fixtures entirely in memory.
const pm=summarize.performanceMetrics;
const line=(batch,values,part=1,parts=1,startup=0)=>
 "12:34:56 INFO larp_gpu::samples: Biggoose timing v1 batch="+batch+" part="+part+"/"+parts+" startup="+startup+" us=["+values.join(", ")+"]";
function batch(id,values,startup=0){
 const group=[];
 for(let i=0;i<values.length;i+=120)group.push(line(id,values.slice(i,i+120),i/120+1,Math.ceil(values.length/120),startup));
 return group.join("\n");
}
const repeated=(n,us)=>Array(n).fill(us);
const trace=(lines,run="one")=>pm.frameWindow({samples:lines.join("\r\n"),run});
assert.equal(pm.frameWindow(),null);
assert.equal(pm.frameWindow({tail:line(1,[22000])}),null);
assert.equal(pm.frameWindow({samples:"times between presents over 900 frames: 99th 44.0"}),null);
assert.equal(trace([line(1,[50000],1,1,1)]),null);
assert.equal(trace([line(1,[50000],2,2)]),null);
assert.equal(trace([line(1,[50000],1,2)]),null);
assert.equal(trace([line(1,repeated(121,16000))]),null);
for(const malformed of [[-1],[0],[1.5],[4294967296],[""],["5",""],["NaN"],["1 2"]])
 assert.equal(trace([line(1,malformed)]),null);
const joined=trace([
 "cut off... part=1/2 startup=0 us=[777]",line(1,[555],2,2),
 batch(2,[99000],1),line(3,[22000,11000],1,2),"hitch: frame interval dt_ms=148",line(3,[17000],2,2),
 line(4,[20000]),line(5,[99999],1,2),"Biggoose timing v1 batch=5 part=2/2 startup=0 us=[12"
]);
assert.deepEqual(joined.intervals,[22000,11000,17000,20000]);
assert.deepEqual([joined.first,joined.last,joined.low,joined.ready],[3,4,null,false]);
assert.equal(pm.snapshot(joined,"too short"),null);
for(const gap of [
 [line(2,[555],1,2)], [line(2,[555],2,2)], [line(2,[20000],1,1,1)],
 [line(2,[0])],[line(2,[123],1,3),line(2,[456],3,3)],
 [line(2,[123],1,2),line(2,[456],2,3)], []
]){
 const reset=trace([line(1,[9000]),...gap,line(3,[21000])]);
 assert.deepEqual(reset.intervals,[21000],"never bridge a gap, invalid fragment or startup");
}
const measured=trace([batch(1,[...repeated(198,10000),200000,100000])]);
assert.equal(measured.count,200);
assert.equal(measured.low,2e6/300000);
assert.equal(measured.p99,10);
assert.equal(measured.long,1);
assert.equal(measured.fps,200e6/2280000);
assert.equal(measured.ready,false);

const hundredFrames=(n,us)=>Array.from({length:n},(_,i)=>batch(i+1,repeated(100,us)));
const baseLines=hundredFrames(7,50000);
const a=trace(baseLines,"run/path/private");
assert.deepEqual([a.elapsed,a.count,a.first,a.last,a.ready],[30000000,600,2,7,true]);
assert.equal(a.fps,20);
assert.equal(a.low,20);
assert.equal(a.p99,50);
assert.equal(a.long,0);
const framegen=pm.frameWindow({startup:"LARP_FRAME_GENERATION=6x",samples:baseLines.join("\n")});
assert.equal(framegen.fps,20);
const boundary=trace([batch(1,repeated(605,50001))]);
assert.deepEqual([boundary.count,boundary.elapsed,boundary.ready],[600,30000600,true]);
assert.equal(trace([batch(1,repeated(99,303031))]).ready,false);
assert.equal(trace([batch(1,[1000000,...repeated(300,99000)])]).ready,false);
const name=pm.suggestion("  LARP_UPSCALER=dlss\nLARP_FRAME_RATE=30\nLARP_RESOLUTION=1920x1080\nLARP_FRAME_GENERATOR=mvfg\nLARP_FRAME_GENERATION=2x");
assert.equal(name,"1920×1080 · DLSS · 30 FPS · MVFG 2×");
assert.equal(pm.suggestion(gooseSettings),"GooseFG 2×");
assert.equal(pm.suggestion("LARP_UPSCALER=E:\\private\nLARP_FRAME_RATE=0.5\nLARP_FRAME_GENERATOR=path"),"");
const saved=pm.snapshot(a,"  city  ");
assert.equal(saved.name,"city");
assert.equal(pm.label("a".repeat(100)).length,48);
assert.doesNotMatch(JSON.stringify(saved),/private|intervals|samples|startup/);
assert.deepEqual(pm.restore(JSON.parse(JSON.stringify(saved))),saved);
assert.equal(pm.restore({...saved,fps:0}),null);
assert.equal(pm.restore({...saved,count:-3}),null);
assert.equal(pm.restore({...saved,elapsed:123}),null);
assert.equal(pm.restore({...saved,long:100000}),null);
assert.deepEqual(pm.restore({...saved,log:"ignored"}),saved);
assert.equal(pm.overlaps(saved,a),true);
assert.equal(pm.compare(saved,a),null);
assert.equal(pm.overlaps(saved,trace(hundredFrames(12,50000),"run/path/private")),true);
assert.equal(pm.overlaps(saved,trace(hundredFrames(13,50000),"run/path/private")),false);
assert.equal(pm.overlaps(saved,trace(baseLines,"other run")),false);
const b=pm.snapshot(trace([batch(1,repeated(750,40000))],"second"),"park");
assert.deepEqual(pm.compare(saved,b),{fps:25,low:25,p99:-10,long:0});
assert.equal(pm.compare(null,b),null);
console.log("30-second timing, gaps, startup exclusion, percentiles and local A/B comparison passed.");
