using System.Text;
using Pbr.Core;

/// <summary>Builds one self-contained HTML page (images inline) comparing before and after.</summary>
static class Report
{
    const int WebMax = 512;

    static string Uri(string file)
    {
        var img = FloatImage.Load(file);
        if (img.Width > WebMax || img.Height > WebMax)
        {
            int s = Math.Max(img.Width, img.Height) / WebMax;
            img = Filters.ResizeLanczos(img, img.Width / s, img.Height / s);
        }
        return "data:image/png;base64," + Convert.ToBase64String(img.EncodePng());
    }

    static string Raw(string file) => "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(file));

    public static void Build(string outDir, IEnumerable<(string Name, string Label, string Source, long Ms)> textures,
        IEnumerable<(string Name, string Label, string Source)> icons, IReadOnlyList<(string Slug, string Label)> models,
        IEnumerable<(string Name, string Label, string Source)> chained)
    {
        var sb = new StringBuilder();
        sb.Append(Head);
        if (chained.Any())
        {
            sb.Append("<section><h2>The chain: UltraSharp 4×, then PBR maps</h2><p class=lead>A 128×128 crop of each texture, shown at 4×. " +
                      "<b>Before</b>: the maps generated at the original size and magnified (Lanczos-3), the way a 4× display would show them today. " +
                      "<b>After</b>: the texture upscaled by 4x-UltraSharp first, the maps generated from the 4× result. Both lit the same way; move the mouse to move the light.</p>");
            foreach (var c in chained)
            {
                string d = Path.Combine(outDir, c.Name);
                sb.Append($"<article class=chain><h3>{c.Label} <span class=src>{c.Source}</span></h3>");
                sb.Append("<div class=pair><figure><figcaption>Before: maps at 1×, magnified</figcaption><canvas class=before></canvas></figure>");
                sb.Append("<figure><figcaption>After: UltraSharp 4×, then maps</figcaption><canvas class=after></canvas></figure></div>");
                foreach (var side in new[] { "before", "after" })
                {
                    sb.Append($"<div class=maps><span class=side>{(side == "before" ? "Before" : "After")}</span>");
                    foreach (var (map, label) in new[] { ("original", "Colour"), ("base", "Base (de-lit)"), ("height", "Height"), ("normal", "Normal"), ("ao", "AO"), ("roughness", "Roughness") })
                        sb.Append($"<figure><img data-key={side}_{map} src=\"{Raw(Path.Combine(d, $"{side}_{map}.png"))}\"><figcaption>{label}</figcaption></figure>");
                    sb.Append("</div>");
                }
                sb.Append("</article>");
            }
            sb.Append("</section>");
        }
        sb.Append("<section><h2>Textures: generated PBR maps</h2><p class=lead>Move the mouse over a picture to move the light. " +
                  "<b>Before</b> is the texture as it is today, lit with the normal map you pick; <b>After</b> is the de-lit base colour with the prototype's normal, AO and roughness.</p>");
        int k = 0;
        foreach (var t in textures)
        {
            string d = Path.Combine(outDir, t.Name);
            string F(string f) => Path.Combine(d, f);
            bool hasGiven = File.Exists(F("given_normal.png")), hasRemake = File.Exists(F("remake_normal.png"));
            sb.Append($"<article class=tex data-id={k}><h3>{t.Label} <span class=src>{t.Source} · maps in {t.Ms} ms (CPU)</span></h3>");
            sb.Append("<div class=pair><figure><figcaption>Before <select class=nsrc>");
            if (hasGiven) sb.Append("<option value=given>with the original's own normal map</option>");
            if (hasRemake) sb.Append("<option value=remake>with the remake's current generator</option>");
            sb.Append("<option value=flat>flat (no normal map)</option></select></figcaption><canvas class=before></canvas></figure>");
            sb.Append("<figure><figcaption>After (prototype)</figcaption><canvas class=after></canvas></figure></div>");
            sb.Append("<div class=maps>");
            void Map(string file, string label, string key)
            {
                if (!File.Exists(F(file))) return;
                sb.Append($"<figure><img data-key={key} src=\"{Uri(F(file))}\"><figcaption>{label}</figcaption></figure>");
            }
            Map("original.png", "Original", "original");
            Map("base.png", "Base colour (de-lit)", "base");
            Map("height.png", "Height", "height");
            Map("normal.png", "Normal (new, OpenGL)", "normal");
            Map("ao.png", "AO", "ao");
            Map("roughness.png", "Roughness", "rough");
            Map("remake_normal.png", "Normal (remake today)", "remake");
            Map("given_normal.png", "Normal (original's own)", "given");
            sb.Append("</div></article>");
            k++;
        }
        sb.Append("</section>");

        sb.Append("<section><h2>Icons and textures: 4× upscale</h2><p class=lead>Original at 1:1, then 4× by nearest neighbour (what a plain magnification shows), by Lanczos-3 " +
                  "(the classic filter) and by the AI models <b>4x-GameAI-2.0</b> (tal, WTFPL; its author says it is not meant for icons) and <b>4x-UltraSharp</b> (Kim2091, CC-BY-NC-SA-4.0: non-commercial, never to be bundled). Both .pth files converted to ONNX in C#, run on DirectML. Hover a 4× picture to see it at 2× zoom.</p>");
        foreach (var ic in icons)
        {
            string d = Path.Combine(outDir, ic.Name);
            sb.Append($"<article class=icon><h3>{ic.Label} <span class=src>{ic.Source}</span></h3><div class=row>");
            sb.Append($"<figure><img class=one src=\"{Raw(Path.Combine(d, "original.png"))}\"><figcaption>Original 1:1</figcaption></figure>");
            sb.Append($"<figure><img src=\"{Raw(Path.Combine(d, "nearest4x.png"))}\"><figcaption>4× nearest (before)</figcaption></figure>");
            sb.Append($"<figure><img src=\"{Raw(Path.Combine(d, "lanczos4x.png"))}\"><figcaption>4× Lanczos-3</figcaption></figure>");
            foreach (var m in models)
                if (File.Exists(Path.Combine(d, $"ai4x_{m.Slug}.png")))
                    sb.Append($"<figure><img src=\"{Raw(Path.Combine(d, $"ai4x_{m.Slug}.png"))}\"><figcaption>4× AI: {m.Label}</figcaption></figure>");
            sb.Append("</div></article>");
        }
        sb.Append("</section>");
        sb.Append(Script);
        File.WriteAllText(Path.Combine(outDir, "comparison.html"), sb.ToString());
    }

    const string Head = """
<!DOCTYPE html><html lang=en><head><meta charset=utf-8><title>PBR prototype: before and after</title>
<style>
:root{color-scheme:dark;--bg:#16181c;--card:#1f2228;--line:#30343c;--text:#e6e6e6;--mute:#9aa0aa;--acc:#d9b45a}
body{margin:0;background:var(--bg);color:var(--text);font:15px/1.5 system-ui,Segoe UI,sans-serif}
header,section{max-width:1180px;margin:0 auto;padding:24px}
h1{font-size:26px;margin:0 0 6px}h2{font-size:20px;margin:24px 0 4px;color:var(--acc)}h3{font-size:16px;margin:0 0 12px}
.lead,.src{color:var(--mute)}.src{font-weight:400;font-size:13px;margin-left:8px}
article{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:16px;margin:16px 0}
.pair{display:grid;grid-template-columns:1fr 1fr;gap:16px}
.pair canvas{width:100%;aspect-ratio:1;image-rendering:auto;border-radius:6px;cursor:crosshair;background:#000}
figure{margin:0}figcaption{font-size:13px;color:var(--mute);margin:4px 0}
select{background:#111;color:var(--text);border:1px solid var(--line);border-radius:4px;font:inherit;font-size:12px}
.maps{display:grid;grid-template-columns:repeat(auto-fill,minmax(128px,1fr));gap:10px;margin-top:14px}
.side{grid-column:1/-1;font-size:13px;color:var(--acc);margin-top:4px}.maps img{width:100%;aspect-ratio:1;object-fit:cover;border-radius:4px;display:block}
.icon .row{display:flex;gap:20px;align-items:flex-end;flex-wrap:wrap}
.icon img{display:block;border-radius:4px;background:repeating-conic-gradient(#2a2d33 0 25%,#202328 0 50%) 0 0/16px 16px}
.icon img:not(.one){max-width:384px;transition:transform .15s;transform-origin:top left}.icon img:not(.one):hover{transform:scale(2);position:relative;z-index:5;box-shadow:0 0 0 2px var(--acc)}
</style></head><body><header><h1>PBR texture prototype: before and after</h1>
<p class=lead>Basic C# prototype (Pbr.Core: BCnEncoder.Net DDS decode, float planes, Gaussian de-lighting, DoG height, Scharr normals, fast AO, roughness heuristic, Lanczos-3). Data: the player's converted SAdK install. No GPU, no AI model.</p></header>
""";

    const string Script = """
<script>
const lin=c=>{c/=255;return c<=0.04045?c/12.92:Math.pow((c+0.055)/1.055,2.4)};
const LUT=new Float32Array(256);for(let i=0;i<256;i++)LUT[i]=lin(i);
const toS=c=>{c=c<=0?0:c>=1?1:c;return 255*(c<=0.0031308?c*12.92:1.055*Math.pow(c,1/2.4)-0.055)};
function pixels(img){const c=document.createElement('canvas');c.width=img.naturalWidth;c.height=img.naturalHeight;const g=c.getContext('2d');g.drawImage(img,0,0);return g.getImageData(0,0,c.width,c.height).data}
function shade(cv,m,light){
  const w=m.w,h=m.h;cv.width=w;cv.height=h;const g=cv.getContext('2d');const out=g.createImageData(w,h);const o=out.data;
  const lx0=light.x*w,ly0=light.y*h,lz=1.0*w;
  for(let y=0;y<h;y++)for(let x=0;x<w;x++){const i=(y*w+x)*4;
    let nx=0,ny=0,nz=1;if(m.n){nx=m.n[i]/127.5-1;ny=m.n[i+1]/127.5-1;nz=m.n[i+2]/127.5-1;const l=Math.hypot(nx,ny,nz)||1;nx/=l;ny/=l;nz/=l}
    let Lx=lx0-x,Ly=-(ly0-y),Lz=lz;const ll=Math.hypot(Lx,Ly,Lz);Lx/=ll;Ly/=ll;Lz/=ll;
    const nl=Math.max(0,nx*Lx+ny*Ly+nz*Lz);
    let Hx=Lx,Hy=Ly,Hz=Lz+1;const hl=Math.hypot(Hx,Hy,Hz);const nh=Math.max(0,(nx*Hx+ny*Hy+nz*Hz)/hl);
    const r=m.r?Math.max(0.08,m.r[i]/255):0.8;const e=Math.min(512,2/(r*r*r*r)-2);const sp=0.04*(e+2)/8*Math.pow(nh,e)*nl;
    const ao=m.ao?m.ao[i]/255:1;
    for(let c=0;c<3;c++)o[i+c]=toS(LUT[m.b[i+c]]*(0.22*ao+1.15*nl*(0.5+0.5*ao))+sp);
    o[i+3]=255}
  g.putImageData(out,0,0)}
window.addEventListener('load',()=>{
  document.querySelectorAll('article.chain').forEach(a=>{
    const px=k=>pixels(a.querySelector(`img[data-key=${k}]`));
    const w=a.querySelector('img[data-key=after_base]').naturalWidth,h=w;
    const set=s=>({w,h,b:px(s+'_base'),n:px(s+'_normal'),ao:px(s+'_ao'),r:px(s+'_roughness')});
    const B=set('before'),A=set('after');
    const before=a.querySelector('canvas.before'),after=a.querySelector('canvas.after');
    let light={x:0.2,y:0.2},queued=false;
    const draw=()=>{queued=false;shade(before,B,light);shade(after,A,light)};
    const move=e=>{const r=e.target.getBoundingClientRect();light={x:(e.clientX-r.left)/r.width,y:(e.clientY-r.top)/r.height};if(!queued){queued=true;requestAnimationFrame(draw)}};
    before.addEventListener('mousemove',move);after.addEventListener('mousemove',move);draw()});
  document.querySelectorAll('article.tex').forEach(a=>{
    const im=k=>a.querySelector(`img[data-key=${k}]`);const px=k=>im(k)?pixels(im(k)):null;
    const o=im('original');const w=o.naturalWidth,h=o.naturalHeight;
    const P={original:px('original'),base:px('base'),normal:px('normal'),ao:px('ao'),rough:px('rough'),remake:px('remake'),given:px('given')};
    const before=a.querySelector('canvas.before'),after=a.querySelector('canvas.after'),sel=a.querySelector('select.nsrc');
    let light={x:0.2,y:0.2},queued=false;
    const draw=()=>{queued=false;
      shade(before,{w,h,b:P.original,n:sel.value==='flat'?null:P[sel.value]},light);
      shade(after,{w,h,b:P.base,n:P.normal,ao:P.ao,r:P.rough},light)};
    const move=e=>{const r=e.target.getBoundingClientRect();light={x:(e.clientX-r.left)/r.width,y:(e.clientY-r.top)/r.height};if(!queued){queued=true;requestAnimationFrame(draw)}};
    before.addEventListener('mousemove',move);after.addEventListener('mousemove',move);sel.addEventListener('change',draw);draw()})});
</script></body></html>
""";
}
