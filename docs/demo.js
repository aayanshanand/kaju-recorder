const $ = s => document.querySelector(s)
const menu = $('#menu')
function toggle(open) {
  $('#links').classList.toggle('open', open)
  menu.setAttribute('aria-expanded', open)
  menu.textContent = open ? '×' : '☰'
}
menu.onclick = () => toggle(!$('#links').classList.contains('open'))
$('#links').onclick = () => toggle(false)
const art = $('.art')
art.onpointermove = e => {
  if (e.pointerType !== 'mouse') return
  const r = art.getBoundingClientRect()
  art.style.setProperty('--x', ((e.clientX-r.left)/r.width-.5)*14+'px')
  art.style.setProperty('--y', ((e.clientY-r.top)/r.height-.5)*12+'px')
}
art.onpointerleave = () => art.removeAttribute('style')
;[5,12,20,14,23,9,18,24,13,7,14,9,5].forEach((h,i) => {
  const bar = document.createElement('b')
  bar.style.height = h+'px'
  bar.style.animationDelay = -i*.39+'s'
  $('.levels').append(bar)
})
let sound = true, timer, epoch
const cues = ['Start.wav','Saved.wav'].map(path => new Audio(path))
function play(i) {
  if(!sound) return
  cues.forEach(c=>c.pause())
  cues[i].currentTime=0
  cues[i].play().catch(()=>{})
}
$('#sound').onclick = () => {
  sound=!sound
  $('#sound').setAttribute('aria-pressed',sound)
  $('#sound').textContent='Sound cues · '+(sound?'On':'Off')
  if(sound) play(0)
}
const selected = id => $(id+' [aria-pressed=true]').textContent
function settings() {
  const res=selected('#resolution'), fps=selected('#fps')
  return res+' at '+fps
}
function explain() {
  const mode=settings()
  $('#message').textContent=mode==='720p at 30 fps'?'Performance boost uses this target with GPU encoding at 3 Mbps.':
    mode.includes('30 fps')?'30 fps reduces recording load on slower PCs.':mode.includes('50 fps')?'50 fps reduces encoding work compared with 60 fps.':'Higher resolutions can increase GPU load. Check a practice clip first.'
}
let clip=null, running=false, stopLimit, saveTimeout
const message=$('#message')
function retry(){
  message.textContent='Preview unavailable. '
  const a=document.createElement('a')
  a.textContent='Reload the latest demo'
  a.href='./?demo='+Date.now()+'#demo'
  a.style.textDecoration='underline'
  message.append(a)
}
function clearClip(){
  clearTimeout(saveTimeout)
  try{clip?.reset()}catch{}
  const panel=$('#sample')
  if(panel)panel.hidden=true
}
document.querySelectorAll('fieldset button').forEach(btn=>btn.onclick=()=>{
  clearClip()
  btn.parentElement.querySelectorAll('button').forEach(b=>b.setAttribute('aria-pressed',b===btn))
  $('#status').textContent='Ready'
  $('#clock').textContent=$('.stamp span').textContent='00:00:00'
  explain()
})
explain()
function tick(){
  const elapsed=Math.min(30000,Math.max(0,performance.now()-epoch))
  const time=new Date(elapsed).toISOString().slice(11,19)
  $('#clock').textContent=time
  $('.stamp span').textContent=time
}
function record(active){
  if(active===running)return
  running=active
  $('#start').disabled=active
  $('#stop').disabled=!active
  document.querySelectorAll('fieldset').forEach(f=>f.disabled=active)
  $('#status').classList.toggle('live',active)
  if(active){
    clearClip()
    epoch=performance.now()
    tick()
    timer=setInterval(tick,100)
    stopLimit=setTimeout(()=>record(false),30000)
    $('#status').textContent='Recording'
    message.textContent=settings()+' · Press F10 or Stop & save to finish the demo.'
    try{
      if(!clip)clip=makePracticeClip()
      clip.start(parseInt(selected('#resolution')),parseInt(selected('#fps')),()=>record(false))
    }catch{
      clearClip()
      clip=null
      retry()
    }
  }else{
    clearInterval(timer)
    clearTimeout(stopLimit)
    timer=null
    tick()
    $('#status').textContent='Saving'
    message.textContent='Preparing your practice clip…'
    try{
      clip.stop()
      saveTimeout=setTimeout(()=>{
        if($('#status').textContent==='Saving'){
          $('#status').textContent='Stopped'
          retry()
        }
      },6500)
    }catch{
      $('#status').textContent='Stopped'
      retry()
    }
  }
  play(active?0:1)
}
$('#start').onclick=()=>record(true)
$('#stop').onclick=()=>record(false)
document.addEventListener('keydown',e=>{
  if(e.key==='Escape')toggle(false)
  if(e.repeat||e.ctrlKey||e.altKey||e.metaKey||!['F9','F10'].includes(e.key))return
  const r=$('#demo').getBoundingClientRect()
  if(!timer&&(r.bottom<100||r.top>innerHeight-100))return
  e.preventDefault()
  record(e.key==='F9')
})



// Draw only this synthetic scene. No camera, microphone or screen permissions.
function makePracticeClip(){
 const get=id=>document.getElementById(id)
 const canvas=get('range'), video=get('player'), save=get('saveclip'), info=get('clipinfo')
 const c=canvas.getContext('2d',{alpha:false,willReadFrequently:true})
 if(!c)throw Error('Canvas unavailable')
 let raf,stream,recorder,url,deadline,run=0,ready=false,stopping=false,flush
 const ink='#151720',orange='#ff5426',cream='#fff4d6'
 function line(x,y,X,Y,color,width=2){
   c.beginPath();c.moveTo(x,y);c.lineTo(X,Y);c.lineWidth=width;c.strokeStyle=color;c.stroke()
 }
 function disc(x,y,r,color){
   c.fillStyle=color;c.beginPath();c.arc(x,y,r,0,Math.PI*2);c.fill()
 }
 function draw(t){
   const grad=c.createLinearGradient(0,0,0,370)
   grad.addColorStop(0,'#513354');grad.addColorStop(.55,'#f26a48');grad.addColorStop(1,'#ffd58a')
   c.fillStyle=grad;c.fillRect(0,0,1280,720);disc(862,236,145,'#ffedab')
   for(let layer=0;layer<3;layer++){
     c.fillStyle=['#be5551','#663747','#292335'][layer]
     c.beginPath();c.moveTo(0,430)
     for(let i=-3;i<=28;i++){
       const x=i*58+Math.sin(t*.7)*10*(layer+1)
       c.lineTo(x,200+64*layer+Math.sin(i*8+layer)*31+Math.cos(i*4)*21+85*Math.sin(x/410))
     }
     c.lineTo(1350,440);c.closePath();c.fill()
   }
   c.fillStyle=ink;c.fillRect(0,382,1280,338)
   for(let i=-16;i<=16;i++)line(640+i*45,382,640+i*190,720,'#433443')
   for(let i=0;i<11;i++)line(0,382+i*i*3.4,1280,382+i*i*3.4,'#433443')
   for(const x of [30,185,1095,1250]){
     const h=(x<100||x>1200)?310:190
     c.fillStyle=ink;c.fillRect(x-28,425-h,56,h)
     line(x-26,430-h,x+26,430-h,orange,9)
     for(let j=0;j<4;j++)line(x-14,454-h+j*20,x+13,454-h+j*20,'#66505a',6)
   }
   const n=Math.floor(t/1.4),f=t/1.4-n
   function pos(i){return [640+Math.sin(2.4*i+1)*334,320+Math.cos(4*i)*95]}
   const [x,y]=pos(n),[px,py]=pos(n-1)
   const u=Math.min(1,f*1.8),a=u*u*(3-2*u),cx=px+(x-px)*a,cy=py+(y-py)*a
   if(f<.61){
     c.fillStyle='#252533';c.fillRect(x-8,y,16,480-y)
     const scale=Math.min(1,.4+f*6)
     ;[ink,cream,orange,cream,ink,orange].forEach((color,i)=>disc(x,y,(75-12*i)*scale,color))
   }else{
     const d=(f-.61)/.39
     c.globalAlpha=1-d
     for(let i=0;i<22;i++){
       const s=i*2.4,r=45+d*(68+130*Math.sin(i)**2)
       const X=x+r*Math.cos(s),Y=y+r*Math.sin(s)+90*d*d
       line(X,Y,X+19*Math.cos(s),Y+19*Math.sin(s),i%2?orange:cream,6)
     }
     c.fillStyle=cream;c.font='bold 42px sans-serif';c.fillText('+100',x+47,y-57*d)
     c.globalAlpha=1
   }
   for(const dir of [-1,1])for(const [color,w] of [[ink,9],['#83ffe2',5]]){
     line(cx+dir*9,cy,cx+dir*32,cy,color,w);line(cx,cy+dir*9,cx,cy+dir*32,color,w)
   }
   disc(cx,cy,3,cream)
   c.fillStyle=cream;c.font='bold 28px monospace';c.fillText('KAJU  /  PRACTICE',42,59)
   c.fillText('SCORE  '+String((n+(f>=.61?1:0))*100).padStart(4,'0'),1036,59)
   disc(55,661,10,orange);c.fillText('REC  '+new Date(t*1000).toISOString().slice(11,19),80,671)
   c.fillText(canvas.height+'P',1136,671)
 }
 function reset(){
   run++;ready=stopping=false;clearTimeout(flush);cancelAnimationFrame(raf);clearTimeout(deadline)
   if(recorder?.state==='recording')recorder.stop()
   stream?.getTracks().forEach(track=>track.stop())
   recorder=stream=null
   video.pause();video.removeAttribute('src');video.load()
   if(url)URL.revokeObjectURL(url)
   url=null;save.removeAttribute('href')
   video.hidden=save.hidden=true;canvas.hidden=false
 }
 function start(h,fps,onLimit){
   reset()
   get('sample').hidden=false
   canvas.width=h===480?854:h*16/9;canvas.height=h;c.setTransform(canvas.width/1280,0,0,h/720,0,0)
   const id=run,began=performance.now(),parts=[]
   let last=-100
   function loop(now){
     if(now-last>=1000/fps-1){draw((now-began)/1000);stream?.getVideoTracks()[0]?.requestFrame?.();last=now}
     raf=requestAnimationFrame(loop)
   }
   loop(began)
   info.textContent='Practice range · '+h+'p'
   try{
     const type=['video/webm;codecs=vp8','video/mp4','video/webm'].find(m=>MediaRecorder.isTypeSupported(m))
     if(!type)throw Error()
     stream=canvas.captureStream(fps)
     recorder=new MediaRecorder(stream,{mimeType:type,videoBitsPerSecond:4500000})
     recorder.ondataavailable=e=>{
       if(id!==run||!e.data.size)return
       parts.push(e.data)
       if(e.data.size>1000)ready=true
       if(ready&&stopping)finish()
     }
     recorder.onstop=()=>{
       if(id!==run)return
       stream.getTracks().forEach(track=>track.stop())
       if(parts.reduce((sum,b)=>sum+b.size,0)<1000){unavailable();return}
       const ext=type.includes('mp4')?'mp4':'webm'
       const blob=new Blob(parts,{type:'video/'+ext})
       url=URL.createObjectURL(blob)
       video.src=url;save.href=url
       save.innerHTML='<svg><use href="#down"/></svg> Download clip'
       save.download='Kaju-practice-'+h+'p-'+fps+'fps.'+ext
       canvas.hidden=true;video.hidden=save.hidden=false
       info.textContent=h+'p · '+ext.toUpperCase()+' · '+Math.max(1,Math.round(blob.size/1024))+' KB'
       get('status').textContent='Demo saved'
       get('message').textContent=h+'p at '+fps+' fps target · Play or download your practice clip.'
       video.play().catch(()=>{})
     }
     recorder.start(1000)
     draw(.001)
   }catch{recorder=null;info.textContent='Preview only'}
   deadline=setTimeout(onLimit,30000)
 }
 function unavailable(){
   const id=run
   stream?.getTracks().forEach(track=>track.stop())
   canvas.toBlob(blob=>{
     if(!blob||id!==run)return
     save.href=url=URL.createObjectURL(blob)
     save.download='Kaju-practice.png'
     save.textContent='Download image'
     save.hidden=false
   })
   get('status').textContent='Preview only'
   get('message').textContent='Video export is unavailable. Try a recent Chrome or Edge browser.'
   info.textContent='Practice range · Preview only'
 }
 function stop(){
   clearTimeout(deadline)
   // A cold encoder may need a moment to deliver the first usable chunk.
   if(recorder?.state==='recording'&&!ready){
     stopping=true
     flush=setTimeout(finish,3000)
     return
   }
   finish()
 }
 function finish(){
   stopping=false;clearTimeout(flush)
   clearTimeout(deadline);cancelAnimationFrame(raf)
   if(recorder?.state==='recording')recorder.stop()
   else unavailable()
 }
 return {start,stop,reset}
}


