// Dedicated canvas avoids main-thread idle callbacks while the queue UI updates.
const image=fetch('/products.png').then(r=>r.blob()).then(createImageBitmap)
self.onmessage=async({data})=>{
  const {id,index,tile,width,format,quality}=data
  const canvas=new OffscreenCanvas(width,width)
  try{
    const ctx=canvas.getContext('2d')!
    ctx.imageSmoothingQuality='high'
    ctx.drawImage(await image,tile%3*512,Math.floor(tile/3)*512,512,512,0,0,width,width)
    ctx.fillStyle='rgba('+((index*79)%255)+','+((index*29)%255)+','+((index*151)%255)+',0.035)'
    ctx.fillRect(0,0,width,width)
    const blob=await canvas.convertToBlob({type:format==='jpg'?'image/jpeg':'image/'+format,quality})
    self.postMessage({id,blob})
  }catch{self.postMessage({id})}
  finally{canvas.width=canvas.height=0}
}
export {}
