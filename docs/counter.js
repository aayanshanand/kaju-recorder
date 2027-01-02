// GitHub ZIP downloads only. Demo clips and source archives are excluded.
;(function(){
 const badge=document.querySelector('#downloads'),label=badge.querySelector('span')
 const interval=300000
 let busy=false,last=0
 function show(count,at,cached){
   label.textContent=count.toLocaleString()+' download'+(count===1?'':'s')+(cached?' · last known':'')
   badge.classList.toggle('live',!cached)
   badge.title='Windows ZIP downloads on GitHub · Checked '+new Date(at).toLocaleString()+' · Refreshes every 5 minutes'
 }
 try{
   const saved=JSON.parse(localStorage.getItem('kaju-downloads'))
   if(saved&&Number.isSafeInteger(saved.count))show(saved.count,saved.at,true)
 }catch{}
 async function update(){
   if(busy||document.hidden||Date.now()-last<interval)return
   last=Date.now()
   busy=true
   const controller=new AbortController(),timeout=setTimeout(()=>controller.abort(),15000)
   try{
     // Preserve the last GitHub ZIP totals for retired releases, even during API cache refreshes.
     const retired=new Map([[502622374,4],[502636067,1],[502656332,2],[502658723,5],[502826980,2],[503557395,2],[503897988,2],[507467551,4]])
     let count=0,page=1,latest
     while(true){
       const url='https://api.github.com/repos/aayanshanand/kaju-recorder/releases?per_page=100&page='+page+'&refresh='+Math.floor(last/interval)
       const res=await fetch(url,{signal:controller.signal,credentials:'omit'})
       if(!res.ok)throw Error()
       const items=await res.json()
       for(const release of items){
         if(release.draft)continue
         for(const asset of release.assets){
           if(asset.name!=='Kaju-Recorder.zip'||asset.state!=='uploaded')continue
           retired.delete(release.id)
           count+=asset.download_count
           if(!release.prerelease&&!latest)latest={tag:release.tag_name,size:asset.size}
         }
       }
       if(items.length<100)break
       page++
     }
     for(const downloads of retired.values())count+=downloads
     if(!latest||!Number.isSafeInteger(count))throw Error()
     show(count,last,false)
     document.querySelector('#version').textContent=latest.tag.toUpperCase()
     document.querySelector('#size').textContent=Math.round(latest.size/1024)+' KB ZIP'
     try{localStorage.setItem('kaju-downloads',JSON.stringify({count,at:last}))}catch{}
   }catch{
     if(badge.classList.contains('live'))label.textContent+=' · last known'
     else if(!label.textContent.includes('last known'))label.textContent='View downloads on GitHub ↗'
     badge.classList.remove('live')
   }finally{clearTimeout(timeout);busy=false}
 }
 update()
 setInterval(update,interval)
 document.addEventListener('visibilitychange',update)
})()
