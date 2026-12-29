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
  $('#message').textContent=mode==='720p at 60 fps'?'GPU resize is available with a 1080p source and the mic off.':
    mode.includes('45 fps')?'45 fps reduces the number of frames the app needs to encode.':'Higher resolutions can increase GPU load. Check a practice clip first.'
}
document.querySelectorAll('fieldset button').forEach(btn=>btn.onclick=()=>{
  sampleClip.reset();document.querySelector("#sample").hidden=true
  btn.parentElement.querySelectorAll('button').forEach(b=>b.setAttribute('aria-pressed',b===btn))
  $('#status').textContent='Ready'
  $('#clock').textContent='00:00:00'
  explain()
})
explain()
function tick(){
  const time=new Date(performance.now()-epoch).toISOString().slice(11,19)
  $('#clock').textContent=time
  $('.stamp span').textContent=time
}
function record(active) {
  if(active===Boolean(timer))return
  $('#start').disabled=active
  $('#stop').disabled=!active
  document.querySelectorAll('fieldset').forEach(f=>f.disabled=active)
  $('#status').textContent=active?'Recording':'Demo saved'
  $('#status').classList.toggle('live',active)
  if(active){
    epoch=performance.now()
    sampleClip.start(parseInt(selected('#resolution')),parseInt(selected('#fps')),()=>record(false))
    tick()
    timer=setInterval(tick,250)
    $('#message').textContent=settings()+' · Press F10 or Stop & save to finish the demo.'
  } else {
    clearInterval(timer)
    timer=null
    tick()
    document.querySelector("#status").textContent="Saving"
    document.querySelector("#message").textContent="Preparing your practice clip…"
    sampleClip.stop()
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


