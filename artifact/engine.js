/* Image Merge's engine. Everything heavy runs on the graphics chip (WebGL2).
 * Images are held as OKLab colour in textures; row 0 of every texture is the top of the picture. */
'use strict';

const MergeEngine = (() => {

const VERT = `#version 300 es
void main(){vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(p*2.0-1.0,0.0,1.0);}`;

const HEAD = `#version 300 es
precision highp float;
precision highp sampler2D;
precision highp sampler2DArray;
uniform vec2 res;
#define UV (gl_FragCoord.xy/res)
#define PX ivec2(gl_FragCoord.xy)
float sat(float v){return clamp(v,0.0,1.0);}
vec3 toLinear(vec3 c){return mix(c/12.92,pow((c+0.055)/1.055,vec3(2.4)),step(0.04045,c));}
vec3 toSrgb(vec3 c){c=clamp(c,0.0,1.0);return mix(c*12.92,1.055*pow(c,vec3(1.0/2.4))-0.055,step(0.0031308,c));}
vec3 linearToLab(vec3 c){
  vec3 t=pow(max(mat3(0.4122214708,0.2119034982,0.0883024619, 0.5363325363,0.6806995451,0.2817188376, 0.0514459929,0.1073969566,0.6299787005)*c,0.0),vec3(1.0/3.0));
  return mat3(0.2104542553,1.9779984951,0.0259040371, 0.7936177850,-2.4285922050,0.7827717662, -0.0040720468,0.4505937099,-0.8086757660)*t;}
vec3 labToLinear(vec3 k){
  vec3 t=mat3(1.0,1.0,1.0, 0.3963377774,-0.1055613458,-0.0894841775, 0.2158037573,-0.0638541728,-1.2914855480)*k;
  return clamp(mat3(4.0767416621,-1.2684380046,-0.0041960863, -3.3077115913,2.6097574011,-0.7034186147, 0.2309699292,-0.3413193965,1.7076147010)*(t*t*t),0.0,1.0);}
vec3 rgbToLab(vec3 c){return linearToLab(toLinear(c));}
vec3 labToRgb(vec3 k){return toSrgb(labToLinear(k));}
float hash(vec2 p){vec3 q=fract(vec3(p.xyx)*vec3(0.1031,0.1030,0.0973));q+=dot(q,q.yzx+33.33);return fract((q.x+q.y)*q.z);}
float vnoise(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);
  return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+1.0),f.x),f.y);}
`;

const SHADERS = {

copy: `uniform sampler2D t;out vec4 o;void main(){o=texture(t,UV);}`,

/* One layer placed on the canvas: crop or letterbox, then the layer's own zoom, turn and offset. */
place: `uniform sampler2D src;uniform vec2 srcSize,offset;uniform float zoom,angle,contain,flip;out vec4 o;
void main(){
  vec2 p=gl_FragCoord.xy-res*0.5-offset*res;
  float c=cos(angle),s=sin(angle);p=mat2(c,-s,s,c)*p;
  vec2 r=res/srcSize;float fit=contain>0.5?min(r.x,r.y):max(r.x,r.y);
  vec2 uv=p/(srcSize*fit*zoom)+0.5;
  if(flip>0.5)uv.x=1.0-uv.x;
  float inside=1.0;
  if(contain>0.5)inside=step(0.0,uv.x)*step(uv.x,1.0)*step(0.0,uv.y)*step(uv.y,1.0);
  else uv=1.0-abs(1.0-mod(uv,2.0));
  o=vec4(rgbToLab(texture(src,uv).rgb*inside),1.0);
}`,

/* mean of L, L squared, a, b, by repeated halving */
statsInit: `uniform sampler2D t;out vec4 o;
void main(){vec3 k=texelFetch(t,PX,0).rgb;o=vec4(k.x,k.x*k.x,k.y,k.z);}`,
halve: `uniform sampler2D t;out vec4 o;
void main(){ivec2 m=textureSize(t,0)-1,p=PX*2;
  o=0.25*(texelFetch(t,min(p,m),0)+texelFetch(t,min(p+ivec2(1,0),m),0)+texelFetch(t,min(p+ivec2(0,1),m),0)+texelFetch(t,min(p+1,m),0));}`,

chroma: `uniform sampler2D t;uniform vec2 cast_;out vec4 o;
void main(){o=vec4(length(texelFetch(t,PX,0).yz-cast_),0,0,1);}`,
down: `uniform sampler2D t;out vec4 o;
void main(){vec2 d=1.0/vec2(textureSize(t,0));
  o=0.25*(texture(t,UV+vec2(-d.x,-d.y)*0.75)+texture(t,UV+vec2(d.x,-d.y)*0.75)+texture(t,UV+vec2(-d.x,d.y)*0.75)+texture(t,UV+d*0.75));}`,

/* which part of the frame belongs to layer k, for the split styles */
region: `uniform float kind,k,n,seed,travel,moving,scale,angle,soft;out vec4 o;
void main(){
  float v;
  if(kind<0.5){
    float cell=max(res.x,res.y)/((1.5+sqrt(n))*scale);
    vec2 g=gl_FragCoord.xy/cell,i=floor(g),f=fract(g);f=f*f*(3.0-2.0*f);
    float c[4];
    for(int j=0;j<4;j++){vec2 q=i+vec2(j&1,j>>1)+vec2(seed*17.0+k*31.0,k*57.0);
      float p=hash(q)*0.5+travel*(0.3+0.5*hash(q+7.7))*(hash(q+3.1)<0.5?-1.0:1.0);
      c[j]=1.0-abs(2.0*fract(p)-1.0);}
    v=mix(mix(c[0],c[1],f.x),mix(c[2],c[3],f.x),f.y);
    v=sat((v-0.5)/max(soft*2.0,0.05)+0.5);
  }else{
    vec2 p=gl_FragCoord.xy-res*0.5;
    float t;
    if(kind<1.5){float ex=abs(cos(angle))*res.x+abs(sin(angle))*res.y;t=dot(p,vec2(cos(angle),sin(angle)))/ex+0.5;}
    else t=length(p)/(length(res)*0.5);
    float m=n*max(1.0,floor(scale+0.5)),slot=mod(k+seed-1.0,n);
    float d=t*m-travel-(slot+0.5);
    if(moving>0.5||m>n)d-=n*floor(d/n+0.5);
    v=sat(1.0-(abs(d)-0.5+soft*0.5)/max(soft,0.02));
  }
  o=vec4(v,0,0,1);
}`,

accumulate: `uniform sampler2D img,sal,mask,prev0,prev1;uniform float u,mean_,kind;uniform vec2 cast_;
layout(location=0) out vec4 o0;layout(location=1) out vec4 o1;
void main(){
  vec3 k=texelFetch(img,PX,0).rgb;vec2 ab=k.yz-cast_;float chroma=length(ab),lw=u,cw;
  if(kind>1.5){lw=u*exp(14.0*texelFetch(mask,PX,0).r);cw=lw;}
  else{float q=texture(sal,UV).r*10.0;cw=u*(q*q*q*q+1e-6);
    if(kind<0.5){float d=k.x-mean_;lw=u*(0.03+d*d);}}
  o0=texelFetch(prev0,PX,0)+vec4(lw*k.x,lw,cw*ab);
  o1=texelFetch(prev1,PX,0)+vec4(cw,cw*chroma,0,0);
}`,
resolve: `uniform sampler2D acc0,acc1,lum;uniform float useLum;out vec4 o;
void main(){vec4 a=texelFetch(acc0,PX,0),b=texelFetch(acc1,PX,0);
  float L=useLum>0.5?texelFetch(lum,PX,0).r:a.x/a.y;
  o=vec4(L,a.zw/b.x,b.y/b.x);}`,
tone: `uniform sampler2D t;uniform float mean_,contrast,boost;out vec4 o;
void main(){vec4 k=texelFetch(t,PX,0);
  float v=mean_+(k.x-mean_)*contrast,knee=0.12;
  if(v>1.0-knee)v=1.0-knee*exp(-(v-(1.0-knee))/knee);else if(v<knee)v=knee*exp((v-knee)/knee);
  float gain=min(2.5,k.w/max(length(k.yz),1e-5));
  gain=max(0.0,1.0+(gain-1.0)*boost)*(1.0+0.15*boost);
  o=vec4(v,k.yz*gain,1);}`,

/* detail fusion pyramid */
lum: `uniform sampler2D t;out vec4 o;void main(){o=vec4(texelFetch(t,PX,0).r,0,0,1);}`,
detail: `uniform sampler2D fine,coarse,prev;uniform float op;out vec4 o;
void main(){float e=(texelFetch(fine,PX,0).r-texture(coarse,UV).r)*op,d=texelFetch(prev,PX,0).r;
  o=vec4(abs(e)>abs(d)?e:d,0,0,1);}`,
addScaled: `uniform sampler2D prev,t;uniform float w;out vec4 o;void main(){o=texelFetch(prev,PX,0)+w*texture(t,UV);}`,
collapse: `uniform sampler2D coarse,detail;out vec4 o;void main(){o=vec4(texture(coarse,UV).r+texelFetch(detail,PX,0).r,0,0,1);}`,

sum: `uniform sampler2D img,prev;uniform float u,light;out vec4 o;
void main(){vec3 k=texelFetch(img,PX,0).rgb;if(light>0.5)k=labToLinear(k);o=texelFetch(prev,PX,0)+vec4(u*k,u);}`,
mean: `uniform sampler2D acc;uniform float light;out vec4 o;
void main(){vec4 a=texelFetch(acc,PX,0);vec3 k=a.rgb/a.a;o=vec4(light>0.5?linearToLab(k):k,1);}`,
composite: `uniform sampler2D under,img;uniform float op,kind;out vec4 o;
void main(){vec3 a=texelFetch(under,PX,0).rgb,b=texelFetch(img,PX,0).rgb;
  if(kind>1.5)a=linearToLab(1.0-(1.0-labToLinear(a))*(1.0-op*labToLinear(b)));
  else if(kind<0.5?b.x>a.x:b.x<a.x)a=mix(a,b,op);
  o=vec4(a,1);}`,
farthest: `uniform sampler2D prev,img,mean_;uniform float u;out vec4 o;
void main(){vec3 k=texelFetch(img,PX,0).rgb,d=k-texelFetch(mean_,PX,0).rgb;
  float far=u*(d.x*d.x+2.0*dot(d.yz,d.yz))+1e-9;vec4 p=texelFetch(prev,PX,0);
  o=far>p.a?vec4(k,far):p;}`,
median: `uniform sampler2D t0,t1,t2,t3,t4,t5,t6,t7;uniform float n;uniform float w[8];out vec4 o;
void main(){
  vec3 s[8];
  s[0]=texelFetch(t0,PX,0).rgb;s[1]=texelFetch(t1,PX,0).rgb;s[2]=texelFetch(t2,PX,0).rgb;s[3]=texelFetch(t3,PX,0).rgb;
  s[4]=texelFetch(t4,PX,0).rgb;s[5]=texelFetch(t5,PX,0).rgb;s[6]=texelFetch(t6,PX,0).rgb;s[7]=texelFetch(t7,PX,0).rgb;
  int m=int(n);float half_=0.0;for(int i=0;i<m;i++)half_+=w[i]*0.5;
  vec3 r;
  for(int c=0;c<3;c++){
    float v[8],u[8];
    for(int i=0;i<m;i++){float x=s[i][c];int j=i;while(j>0&&v[j-1]>x){v[j]=v[j-1];u[j]=u[j-1];j--;}v[j]=x;u[j]=w[i];}
    float seen=u[0];int at=0;while(at<m-1&&seen<half_-1e-5){at++;seen+=u[at];}
    r[c]=(at<m-1&&abs(seen-half_)<1e-5)?(v[at]+v[at+1])*0.5:v[at];
  }
  o=vec4(r,1);
}`,

/* ---- the effect lab ---- */
motion: `uniform sampler2D now,before;out vec4 o;void main(){o=vec4(sat(abs(texelFetch(now,PX,0).r-texelFetch(before,PX,0).r)*5.0),0,0,1);}`,

lifeStep: `uniform sampler2D prev,img;uniform float frame,seeding,fade;out vec4 o;
void main(){ivec2 s=textureSize(prev,0);float near=0.0;
  for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++){if(x==0&&y==0)continue;near+=texelFetch(prev,(PX+ivec2(x,y)+s)%s,0).r>0.5?1.0:0.0;}
  vec4 me=texelFetch(prev,PX,0);
  float alive=me.r>0.5?((near==2.0||near==3.0)?1.0:0.0):(near==3.0?1.0:0.0);
  vec2 d=1.0/vec2(s);
  float L=texture(img,UV).r,edge=abs(L-texture(img,UV+vec2(d.x,0)).r)+abs(L-texture(img,UV+vec2(0,d.y)).r);
  if(hash(gl_FragCoord.xy+frame*13.7)<edge*seeding+0.002*seeding)alive=1.0;
  o=vec4(alive,max(alive,me.g*fade),0,1);}`,

driver: `uniform sampler2D img,move,life;
uniform float kind,scale,time,angle,warp,hue,loud,beat,seed;out vec4 o;
void main(){
  vec2 px=gl_FragCoord.xy,d=1.0/res;
  vec2 c=(px-res*0.5)/max(res.x,res.y);
  if(warp>0.0)c+=(vec2(vnoise(c*5.0+time*0.3),vnoise(c*5.0+19.0-time*0.3))-0.5)*warp*0.4;
  float ca=cos(angle),sa=sin(angle);vec2 r=mat2(ca,-sa,sa,ca)*c;
  vec3 k=texture(img,UV).rgb;float v=0.0;
  if(kind<0.5)v=(k.x-0.5)*(0.6+scale*0.4)+0.5;                              // brightness
  else if(kind<1.5){float h=atan(k.z,k.y)/6.28318;v=(0.5+0.5*cos((h-hue)*6.28318))*sat(length(k.yz)*9.0*scale);} // colour
  else if(kind<2.5){vec2 e=d*(0.5+2.0/scale);
    v=sat((abs(texture(img,UV+vec2(e.x,0)).r-texture(img,UV-vec2(e.x,0)).r)+abs(texture(img,UV+vec2(0,e.y)).r-texture(img,UV-vec2(0,e.y)).r))*4.0*scale);} // edges
  else if(kind<3.5)v=sat(texture(move,UV).r*2.0*scale);                      // movement
  else if(kind<4.5){float rr=length(c)*2.0;v=sat(loud*1.3*scale-rr+0.3+beat*0.4);} // sound
  else if(kind<5.5)v=0.5+0.5*sin(r.x*scale*25.0+sin(r.y*scale*9.0+time)*2.0+time*2.0); // waves
  else if(kind<6.5)v=0.5+0.5*sin(length(c)*scale*40.0-time*3.0);              // rings
  else if(kind<7.5)v=0.5+0.5*sin(atan(r.y,r.x)*floor(1.0+scale*3.0)+length(c)*scale*30.0-time*2.0); // spiral
  else if(kind<8.5){vec2 g=floor(r*scale*9.0+vec2(time*0.5,0));v=mod(g.x+g.y,2.0);} // checker
  else if(kind<9.5){vec2 g=r*scale*7.0,i=floor(g),f=fract(g);float best=9.0,id=0.0;  // cells
    for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++){vec2 q=i+vec2(x,y)+seed;
      vec2 p=vec2(x,y)+0.5+0.4*sin(time+6.28*vec2(hash(q),hash(q+5.0)))-f;float l=dot(p,p);if(l<best){best=l;id=hash(q+9.0);}}
    v=id;}
  else if(kind<10.5){vec2 z=r*(2.8/max(scale,0.2)),j=vec2(-0.79+0.08*sin(time*0.4+seed),0.156+0.08*cos(time*0.3));  // fractal
    int it=0;for(int i=0;i<48;i++){z=vec2(z.x*z.x-z.y*z.y,2.0*z.x*z.y)+j;if(dot(z,z)>16.0)break;it++;}
    v=sqrt(float(it)/48.0);}
  else if(kind<11.5){vec2 p=r*scale*6.0+seed;v=0.0;float a=0.6;               // clouds
    for(int i=0;i<4;i++){v+=a*vnoise(p+time*0.4*float(i+1));p*=2.1;a*=0.5;}v=sat((v-0.55)*2.0+0.5);}
  else if(kind<12.5)v=fract(dot(r,vec2(1,0))*scale+0.5-time*0.15);            // gradient (slit scan)
  else v=texture(life,UV).g;                                                   // game of life
  o=vec4(sat(v),0,0,1);
}`,
maskShape: `uniform sampler2D t;uniform float threshold,soft,invert;out vec4 o;
void main(){float s=max(soft,0.004),v=smoothstep(threshold-s,threshold+s,texelFetch(t,PX,0).r);
  o=vec4(invert>0.5?1.0-v:v,0,0,1);}`,

mixPixels: `uniform sampler2D a,b,m;uniform float amount;out vec4 o;
void main(){o=vec4(mix(texelFetch(a,PX,0).rgb,texelFetch(b,PX,0).rgb,texelFetch(m,PX,0).r*amount),1);}`,
push: `uniform sampler2D a,b,m;uniform float amount,angle,other,swirl;out vec4 o;
void main(){vec2 d=6.0/res;
  vec2 g=vec2(texture(m,UV+vec2(d.x,0)).r-texture(m,UV-vec2(d.x,0)).r,texture(m,UV+vec2(0,d.y)).r-texture(m,UV-vec2(0,d.y)).r);
  float v=texture(m,UV).r,t=angle+v*swirl*6.28318;
  vec2 off=(vec2(cos(t),sin(t))*v+g*2.0)*amount*0.12*max(res.x,res.y)/res;
  o=vec4(mix(texture(a,UV+off).rgb,texture(b,UV-off*0.5).rgb,other),1);}`,
detailMix: `uniform sampler2D a,b,aLow,bLow,m;uniform float amount,other;out vec4 o;
void main(){vec3 A=texture(a,UV).rgb,B=texture(b,UV).rgb,AL=texture(aLow,UV).rgb,BL=texture(bLow,UV).rgb;
  float w=texelFetch(m,PX,0).r;
  vec3 ghost=AL+(B-BL)*amount*1.6,rev=BL+(A-AL)*amount*1.6;
  vec3 k=mix(ghost,rev,w);k.x=sat(k.x);o=vec4(mix(k,B,other*(1.0-w)*0.5),1);}`,
recolour: `uniform sampler2D a,b,m;uniform vec4 sa,sb;uniform float amount,other,hueTurn;out vec4 o;
void main(){vec3 k=texelFetch(a,PX,0).rgb,q=texelFetch(b,PX,0).rgb;float w=texelFetch(m,PX,0).r*amount;
  float da=sqrt(max(sa.y-sa.x*sa.x,1e-5)),db=sqrt(max(sb.y-sb.x*sb.x,1e-5));
  vec3 t=vec3((k.x-sa.x)*clamp(db/da,0.6,1.8)+sb.x,mix(q.yz,(k.yz-sa.zw)*1.4+sb.zw,0.35)*1.25);
  float c=cos(hueTurn*w),s=sin(hueTurn*w);t.yz=mat2(c,s,-s,c)*t.yz;
  o=vec4(mix(mix(k,t,w),q,other*0.5),1);}`,

/* living mosaic: tile averages, best match for each tile, then paint */
tileMeans: `uniform sampler2D t;uniform vec2 cells;out vec4 o;
void main(){vec3 s=vec3(0);vec2 base=floor(gl_FragCoord.xy);
  for(int y=0;y<4;y++)for(int x=0;x<4;x++)s+=texture(t,(base+(vec2(x,y)+0.5)/4.0)/cells).rgb;
  o=vec4(s/16.0,1);}`,
match: `uniform sampler2D want,have;uniform float variety,seed,colourWeight;out vec4 o;
void main(){vec3 w=texelFetch(want,PX,0).rgb;ivec2 s=textureSize(have,0);float best=1e9;vec2 at=vec2(0);
  for(int y=0;y<s.y;y++)for(int x=0;x<s.x;x++){vec3 d=texelFetch(have,ivec2(x,y),0).rgb-w;
    float e=d.x*d.x+colourWeight*dot(d.yz,d.yz)+variety*0.03*hash(vec2(PX)*1.7+vec2(x,y)+seed);
    if(e<best){best=e;at=vec2(x,y);}}
  o=vec4(at,0,1);}`,
paintTiles: `uniform sampler2D a,b,pick,want,have,m;uniform vec2 cells,bank;uniform float amount,tint,gap;out vec4 o;
void main(){vec2 g=UV*cells;ivec2 tile=ivec2(floor(g));vec2 f=fract(g);
  vec2 at=texelFetch(pick,tile,0).rg;vec3 k=texture(b,(at+f)/bank).rgb;
  k+=(texelFetch(want,tile,0).rgb-texelFetch(have,ivec2(at),0).rgb)*tint;
  vec2 e=min(f,1.0-f);if(min(e.x,e.y)<gap*0.25)k*=vec3(0.25,0.5,0.5);
  o=vec4(mix(texture(a,UV).rgb,k,texelFetch(m,PX,0).r*amount),1);}`,

/* optical flow (Lucas-Kanade) and the smear that follows it */
grad: `uniform sampler2D now,before;out vec4 o;
void main(){vec2 d=1.0/res;
  float ix=(texture(now,UV+vec2(d.x,0)).r-texture(now,UV-vec2(d.x,0)).r)*0.5;
  float iy=(texture(now,UV+vec2(0,d.y)).r-texture(now,UV-vec2(0,d.y)).r)*0.5;
  float it=texture(now,UV).r-texture(before,UV).r;
  o=vec4(ix*ix,iy*iy,ix*iy,1);}`,
gradT: `uniform sampler2D now,before;out vec4 o;
void main(){vec2 d=1.0/res;
  float ix=(texture(now,UV+vec2(d.x,0)).r-texture(now,UV-vec2(d.x,0)).r)*0.5;
  float iy=(texture(now,UV+vec2(0,d.y)).r-texture(now,UV-vec2(0,d.y)).r)*0.5;
  float it=texture(now,UV).r-texture(before,UV).r;
  o=vec4(ix*it,iy*it,0,1);}`,
flow: `uniform sampler2D s,st;out vec4 o;
void main(){vec3 a=texture(s,UV).rgb;vec2 b=texture(st,UV).rg;
  a.xy+=2e-4;float det=a.x*a.y-a.z*a.z;
  vec2 v=det>1e-9?vec2(-a.y*b.x+a.z*b.y,a.z*b.x-a.x*b.y)/det:vec2(0);
  o=vec4(clamp(v,-6.0,6.0),0,1);}`,
smear: `uniform sampler2D feed,fresh,flow,m;uniform vec2 flowSize;uniform float gain,refresh,block;out vec4 o;
void main(){vec2 uv=UV;
  vec2 fuv=block>1.0?(floor(gl_FragCoord.xy/block)+0.5)*block/res:uv;
  vec2 v=texture(flow,fuv).rg/flowSize;
  vec3 old=texture(feed,uv-v*gain).rgb,k=texelFetch(fresh,PX,0).rgb;
  float keep=(1.0-refresh)*(0.35+0.65*texelFetch(m,PX,0).r);
  o=vec4(mix(k,old,keep),1);}`,

/* frames remembered for the time effects */
toRgb: `uniform sampler2D t;out vec4 o;void main(){o=vec4(labToRgb(texelFetch(t,PX,0).rgb),1);}`,
timeShift: `uniform sampler2DArray hist;uniform sampler2D b,m;uniform float head,slots,depth,other,rainbow,blend;out vec4 o;
vec3 at(float back){float s=mod(head-back+slots*2.0,slots);return texture(hist,vec3(UV,s)).rgb;}
void main(){
  float v=texture(m,UV).r*depth*(slots-1.0),i=floor(v);
  vec3 c=blend>0.5?mix(at(i),at(min(i+1.0,slots-1.0)),v-i):at(floor(v+0.5));
  if(rainbow>0.0){vec3 split=vec3(at(0.0).r,at(floor(depth*(slots-1.0)*0.5)).g,at(floor(depth*(slots-1.0))).b);
    c=mix(c,split,rainbow);}
  o=vec4(mix(rgbToLab(c),texelFetch(b,PX,0).rgb,other),1);}`,

/* ---- finishing touches ---- */
finish: `uniform sampler2D t;
uniform float time,kaleido,kaleidoTurn,mirrorX,mirrorY,swirl,ripple,rippleSize,pixelate,zoomOut,
  chroma,hueShift,saturation,brightness,contrast,posterize,invert,grain,vignette,glow,scanlines,solarise;
out vec4 o;
vec3 sampleRgb(vec2 uv){uv=1.0-abs(1.0-mod(uv,2.0));return labToRgb(texture(t,uv).rgb);}
void main(){
  vec2 p=gl_FragCoord.xy-res*0.5;float big=max(res.x,res.y);
  p/=zoomOut;
  if(mirrorX>0.5)p.x=-abs(p.x);
  if(mirrorY>0.5)p.y=-abs(p.y);
  if(kaleido>1.5){float r=length(p),seg=6.28318/floor(kaleido),a=atan(p.y,p.x)+kaleidoTurn+time*0.1;
    a=abs(mod(a,seg)-seg*0.5);p=r*vec2(cos(a),sin(a));}
  if(swirl!=0.0){float r=length(p)/big,a=swirl*6.0*max(0.0,0.7-r);float c=cos(a),s=sin(a);p=mat2(c,s,-s,c)*p;}
  if(ripple>0.0){float f=rippleSize/big*60.0;p+=vec2(sin(p.y*f+time*3.0),sin(p.x*f+time*2.3))*ripple*big*0.03;}
  if(pixelate>1.0){float s=pixelate*big/720.0;p=(floor(p/s)+0.5)*s;}
  vec2 uv=(p+res*0.5)/res;
  vec3 c;
  if(chroma>0.0){vec2 off=(uv-0.5)*chroma*0.05;c=vec3(sampleRgb(uv+off).r,sampleRgb(uv).g,sampleRgb(uv-off).b);}
  else c=sampleRgb(uv);
  if(glow>0.0){vec2 d=1.5/res;vec3 e=abs(sampleRgb(uv+vec2(d.x,0))-sampleRgb(uv-vec2(d.x,0)))+abs(sampleRgb(uv+vec2(0,d.y))-sampleRgb(uv-vec2(0,d.y)));
    c+=e*glow*2.0;}
  vec3 k=rgbToLab(c);
  float a=hueShift*6.28318,cs=cos(a),sn=sin(a);k.yz=mat2(cs,sn,-sn,cs)*k.yz*saturation;
  c=labToRgb(k);
  c=(c-0.5)*contrast+0.5+brightness;
  if(solarise>0.0)c=mix(c,1.0-abs(2.0*c-1.0),solarise);
  if(posterize>1.5){float n=floor(posterize);c=floor(clamp(c,0.0,0.999)*n)/(n-1.0);}
  c=mix(c,1.0-c,invert);
  if(scanlines>0.0)c*=1.0-scanlines*0.5*step(0.5,fract(gl_FragCoord.y/(big/240.0)));
  c*=1.0-vignette*smoothstep(0.25,0.75,length(uv-0.5));
  c+=(hash(gl_FragCoord.xy+fract(time*7.3)*311.0)-0.5)*grain*0.35;
  o=vec4(clamp(c,0.0,1.0),1);}`,
trail: `uniform sampler2D now,prev;uniform float keep,zoom,turn,kind,drift;out vec4 o;
void main(){vec2 p=gl_FragCoord.xy-res*0.5;float c=cos(turn),s=sin(turn);p=mat2(c,-s,s,c)*p/zoom;p.y+=drift*res.y;
  vec3 a=texelFetch(now,PX,0).rgb,b=texture(prev,(p+res*0.5)/res).rgb;
  vec3 r=kind<0.5?mix(a,b,keep):kind<1.5?max(a,b*keep):kind<2.5?min(a,b+(1.0-keep)):1.0-(1.0-a)*(1.0-b*keep*0.75);
  o=vec4(r,1);}`,
present: `uniform sampler2D t;out vec4 o;void main(){o=texture(t,vec2(UV.x,1.0-UV.y));}`,
};

/* ------------------------------------------------------------------ */
function create() {
  const canvas = document.createElement('canvas');
  const gl = canvas.getContext('webgl2', { preserveDrawingBuffer: true, antialias: false, alpha: false, premultipliedAlpha: false });
  if (!gl) throw new Error('This browser has no WebGL2, which the engine needs. Try an up-to-date Safari or Chrome.');
  if (!gl.getExtension('EXT_color_buffer_float')) throw new Error('This phone cannot render to the kind of image the engine needs.');
  gl.bindVertexArray(gl.createVertexArray());

  const programs = {};
  function program(name) {
    if (programs[name]) return programs[name];
    const p = gl.createProgram();
    for (const [type, text] of [[gl.VERTEX_SHADER, VERT], [gl.FRAGMENT_SHADER, HEAD + SHADERS[name]]]) {
      const s = gl.createShader(type);
      gl.shaderSource(s, text); gl.compileShader(s);
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error('Shader ' + name + ': ' + gl.getShaderInfoLog(s));
      gl.attachShader(p, s);
    }
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error('Shader ' + name + ': ' + gl.getProgramInfoLog(p));
    const uniforms = {};
    for (let i = 0; i < gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); i++) {
      const u = gl.getActiveUniform(p, i), key = u.name.replace('[0]', '');
      uniforms[key] = { type: u.type, at: gl.getUniformLocation(p, u.name) };
    }
    return programs[name] = { p, uniforms };
  }

  /* textures with their framebuffers, made once per name and size */
  let store = new Map();
  function texture(w, h, format, filter) {
    const t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texStorage2D(gl.TEXTURE_2D, 1, format, w, h);
    for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, filter], [gl.TEXTURE_MAG_FILTER, filter], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, k, v);
    return t;
  }
  /* kind: 'f' half float (smooth sampling), 'd' full float (exact), 'b' bytes. count 2 = two outputs. */
  function target(name, w, h, kind = 'f', count = 1) {
    const key = name + ':' + w + 'x' + h;
    let r = store.get(key);
    if (r) return r;
    const textures = [];
    const fb = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, fb);
    for (let i = 0; i < count; i++) {
      const t = texture(w, h, kind === 'd' ? gl.RGBA32F : kind === 'b' ? gl.RGBA8 : gl.RGBA16F, kind === 'd' ? gl.NEAREST : gl.LINEAR);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + i, gl.TEXTURE_2D, t, 0);
      textures.push(t);
    }
    if (count > 1) gl.drawBuffers(textures.map((_, i) => gl.COLOR_ATTACHMENT0 + i));
    r = { fb, w, h, textures, tex: textures[0] };
    store.set(key, r);
    return r;
  }
  function clear(t) { gl.bindFramebuffer(gl.FRAMEBUFFER, t.fb); gl.viewport(0, 0, t.w, t.h); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); }

  function draw(name, values, out) {
    const { p, uniforms } = program(name);
    gl.useProgram(p);
    let unit = 0;
    for (const key in uniforms) {
      const u = uniforms[key];
      let v = key === 'res' ? [out ? out.w : canvas.width, out ? out.h : canvas.height] : values[key];
      if (v === undefined) throw new Error(name + ' is missing ' + key);
      if (u.type === gl.SAMPLER_2D || u.type === gl.SAMPLER_2D_ARRAY) {
        gl.activeTexture(gl.TEXTURE0 + unit);
        gl.bindTexture(u.type === gl.SAMPLER_2D ? gl.TEXTURE_2D : gl.TEXTURE_2D_ARRAY, v.tex || v);
        gl.uniform1i(u.at, unit++);
      } else if (u.type === gl.FLOAT_VEC2) gl.uniform2fv(u.at, v);
      else if (u.type === gl.FLOAT_VEC4) gl.uniform4fv(u.at, v);
      else if (v.length) gl.uniform1fv(u.at, v);
      else gl.uniform1f(u.at, v);
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER, out ? out.fb : null);
    gl.viewport(0, 0, out ? out.w : canvas.width, out ? out.h : canvas.height);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return out;
  }

  /* ---- sources ---- */
  const sources = new Map();   // layer -> uploaded picture
  function upload(layer, image, w, h) {
    let s = sources.get(layer);
    if (!s) { s = { tex: gl.createTexture() }; sources.set(layer, s); }
    gl.bindTexture(gl.TEXTURE_2D, s.tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, image);
    gl.generateMipmap(gl.TEXTURE_2D);
    for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, k, v);
    s.size = [w, h];
  }
  function forget(layer) { const s = sources.get(layer); if (s) { gl.deleteTexture(s.tex); sources.delete(layer); } }

  /* ---- helpers ---- */
  const px = new Float32Array(4);
  function stats(tex, w, h) {
    let cur = draw('statsInit', { t: tex }, target('st0', w, h, 'd'));
    for (let i = 1; cur.w > 1 || cur.h > 1; i++) cur = draw('halve', { t: cur }, target('st' + i, (cur.w + 1) >> 1, (cur.h + 1) >> 1, 'd'));
    gl.bindFramebuffer(gl.FRAMEBUFFER, cur.fb);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.FLOAT, px);
    return { mean: px[0], std: Math.sqrt(Math.max(0, px[1] - px[0] * px[0])), a: px[2], b: px[3], raw: [px[0], px[1], px[2], px[3]] };
  }
  function pyramid(name, tex, w, h, levels) {
    let cur = tex;
    for (let i = 0; i < levels && Math.min(w, h) > 4; i++) { w = (w + 1) >> 1; h = (h + 1) >> 1; cur = draw('down', { t: cur }, target(name + i, w, h)); }
    return cur;
  }

  /* ---------- the twelve blend styles ---------- */
  function style(list, o, st, w, h) {
    const mode = o.mode, n = list.length;
    const out = target('style', w, h);
    const ease = (key, value) => { if (key in st.smooth) value = st.smooth[key] * 0.85 + value * 0.15; return st.smooth[key] = value; };

    if (mode === 'Plain' || mode === 'Exposure' || mode === 'Standout') {
      const light = mode === 'Exposure' ? 1 : 0;
      let a = target('sumA', w, h, 'd'), b = target('sumB', w, h, 'd');
      clear(a);
      for (const l of list) { draw('sum', { img: l.tex, prev: a, u: l.u, light }, b); [a, b] = [b, a]; }
      if (mode !== 'Standout') return draw('mean', { acc: a, light }, out);
      const mean = draw('mean', { acc: a, light: 0 }, target('soMean', w, h));
      clear(a);
      for (const l of list) { draw('farthest', { prev: a, img: l.tex, mean_: mean, u: l.u }, b); [a, b] = [b, a]; }
      return draw('copy', { t: a }, out);
    }
    if (mode === 'Median') {
      const values = { n, w: new Float32Array(8) };
      for (let i = 0; i < 8; i++) { values['t' + i] = list[Math.min(i, n - 1)].tex; values.w[i] = i < n ? list[i].u : 0; }
      return draw('median', values, out);
    }
    if (mode === 'Lighten' || mode === 'Darken' || mode === 'Screen') {
      const kind = mode === 'Lighten' ? 0 : mode === 'Darken' ? 1 : 2;
      let a = target('compA', w, h), b = target('compB', w, h);
      draw('copy', { t: list[0].tex }, a);
      for (let i = 1; i < n; i++) { draw('composite', { under: a, img: list[i].tex, op: Math.min(1, list[i].u), kind }, b); [a, b] = [b, a]; }
      return draw('copy', { t: a }, out);
    }

    const masked = mode === 'Patchwork' || mode === 'Stripes' || mode === 'Rings';
    let a = target('accA', w, h, 'd', 2), b = target('accB', w, h, 'd', 2);
    clear(a);
    let targetStd = 0, total = 0, levels = null, ws = [w], hs = [h], base = null, baseAlt = null, det = [];
    if (mode === 'Detail') {
      levels = 0;
      while (levels < 4 && Math.min(ws[levels], hs[levels]) > 8) { ws.push((ws[levels] + 1) >> 1); hs.push((hs[levels] + 1) >> 1); levels++; }
      det = Array.from({ length: levels }, (_, l) => [target('detA' + l, ws[l], hs[l]), target('detB' + l, ws[l], hs[l])]);
      det.forEach(d => clear(d[0]));
      base = target('baseA', ws[levels], hs[levels]); baseAlt = target('baseB', ws[levels], hs[levels]); clear(base);
    }
    list.forEach((l, k) => {
      const s = stats(l.tex, w, h);
      targetStd += s.std * l.u; total += l.u;
      let cast = [0, 0], sal = l.tex, mask = l.tex;
      if (masked) {
        mask = draw('region', { kind: mode === 'Patchwork' ? 0 : mode === 'Stripes' ? 1 : 2, k, n, seed: o.seed, travel: o.travel, moving: o.moving ? 1 : 0, scale: o.patchScale, angle: o.stripeAngle, soft: o.patchSoft }, target('region', w, h));
      } else {
        const c = 0.75 * Math.min(1, o.boost);
        cast = [ease('a' + k, c * s.a), ease('b' + k, c * s.b)];
        sal = pyramid('sal', draw('chroma', { t: l.tex, cast_: cast }, target('chroma', w, h)).tex, w, h, 3);
      }
      draw('accumulate', { img: l.tex, sal, mask, prev0: a.textures[0], prev1: a.textures[1], u: l.u, mean_: s.mean, cast_: cast, kind: masked ? 2 : mode === 'Detail' ? 1 : 0 }, b);
      [a, b] = [b, a];
      if (levels !== null) {
        let cur = draw('lum', { t: l.tex }, target('g0', w, h));
        for (let i = 0; i < levels; i++) {
          const next = draw('down', { t: cur }, target('g' + (i + 1), ws[i + 1], hs[i + 1]));
          draw('detail', { fine: cur, coarse: next, prev: det[i][0], op: Math.min(1, l.u) }, det[i][1]);
          det[i].reverse(); cur = next;
        }
        draw('addScaled', { prev: base, t: cur, w: l.u }, baseAlt); [base, baseAlt] = [baseAlt, base];
      }
    });
    let lum = a.textures[0];
    if (levels !== null) {
      clear(baseAlt);
      let cur = draw('addScaled', { prev: baseAlt, t: base, w: 1 / total }, target('baseMean', ws[levels], hs[levels]));
      for (let l = levels - 1; l >= 0; l--) cur = draw('collapse', { coarse: cur, detail: det[l][0] }, target('col' + l, ws[l], hs[l]));
      lum = cur.tex;
    }
    const flat = draw('resolve', { acc0: a.textures[0], acc1: a.textures[1], lum, useLum: levels !== null ? 1 : 0 }, target('flat', w, h));
    targetStd /= total;
    const s = stats(flat.tex, w, h);
    let contrast = Math.max(1, Math.min(2.2, targetStd / Math.max(s.std, 1e-4)));
    contrast = ease('contrast', 1 + (contrast - 1) * o.boost);
    return draw('tone', { t: flat, mean_: ease('mean', s.mean), contrast, boost: o.boost }, out);
  }

  /* ---------- one frame ---------- */
  function newState() { return { smooth: {}, frame: 0, head: -1, slots: 0, tick: -1, have: {} }; }

  /* job: {w,h,layers:[{key,strength,zoom,x,y,turn,flip}],contain,p (all slider values),mode,effect,driver,
   *       from ('a'|'b'),time,dt,loud,beat,seed,moving,history:{slots,every}} */
  function render(job, st) {
    const { w, h, p } = job;
    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w; canvas.height = h;
    }
    const size = w + 'x' + h;
    if (st.size !== size) { for (const r of store.values()) { gl.deleteFramebuffer(r.fb); r.textures.forEach(t => gl.deleteTexture(t)); } store = new Map(); if (st.hist) gl.deleteTexture(st.hist); Object.assign(st, newState(), { size, hist: null }); }

    const list = job.layers.map((l, i) => {
      const s = sources.get(l.key);
      const out = draw('place', { src: s.tex, srcSize: s.size, offset: [l.x, l.y], zoom: l.zoom, angle: l.turn, contain: job.contain ? 1 : 0, flip: l.flip ? 1 : 0 }, target('layer' + i, w, h));
      return { tex: out.tex, u: l.strength };
    });
    const active = list.filter(l => l.u > 0);
    if (!active.length) throw new Error('Every layer is at 0% strength.');

    const styleOptions = { mode: job.mode, boost: p.boost, seed: job.seed, travel: job.time * p.motion, moving: job.moving, patchScale: p.patchScale, patchSoft: p.patchSoft, stripeAngle: p.stripeAngle * Math.PI / 180 };
    const A = list[0].tex;
    let composed;

    if (job.effect === 'none' || list.length < 2) {
      composed = style(active, styleOptions, st, w, h).tex;
    } else {
      const overlays = list.slice(1).filter(l => l.u > 0);
      const B = overlays.length > 1 ? style(overlays, styleOptions, st, w, h).tex : (overlays[0] || list[1]).tex;
      composed = effect(job, st, A, B);
    }

    /* finishing touches, then trails */
    const rad = Math.PI / 180;
    const finished = draw('finish', {
      t: composed, time: job.time, kaleido: p.kaleido, kaleidoTurn: p.kaleidoTurn * rad, mirrorX: p.mirrorX, mirrorY: p.mirrorY, swirl: p.swirl,
      ripple: p.ripple, rippleSize: p.rippleSize, pixelate: p.pixelate, zoomOut: p.zoomOut, chroma: p.chroma, hueShift: p.hueShift / 360,
      saturation: p.saturation, brightness: p.brightness, contrast: p.contrast, posterize: p.posterize, invert: p.invert, grain: p.grain,
      vignette: p.vignette, glow: p.glow, scanlines: p.scanlines, solarise: p.solarise,
    }, target('finished', w, h, 'b'));
    let last = finished;
    if (p.trail > 0) {
      const a = target('trailA', w, h, 'b'), b = target('trailB', w, h, 'b');
      const prev = st.trailAt === 'a' ? a : b, next = st.trailAt === 'a' ? b : a;
      if (!st.trailAt) draw('copy', { t: finished }, next);
      else draw('trail', { now: finished, prev, keep: Math.min(0.97, p.trail), zoom: p.trailZoom, turn: p.trailTurn * rad, drift: p.trailDrift * 0.02, kind: p.trailKind }, next);
      st.trailAt = next === a ? 'a' : 'b';
      last = next;
    } else st.trailAt = null;
    draw('present', { t: last });
    st.frame++;
    const err = gl.getError();
    if (err === gl.OUT_OF_MEMORY || gl.isContextLost()) throw new Error('The phone ran out of graphics memory. Reload the page, then pick a smaller size or less time depth.');
    if (err) throw new Error('Graphics error ' + err);
  }

  function effect(job, st, A, B) {
    const { w, h, p } = job, fx = job.effect, kind = job.driver;
    const from = job.from === 'b' ? B : A;
    const out = target('fx', w, h);
    const qw = Math.max(2, w >> 2), qh = Math.max(2, h >> 2);

    /* what moved since the last frame */
    const usesFlow = fx === 'smear', usesMotion = kind === 3 && fx !== 'none';
    let move = from, flow = null;
    if (usesFlow || usesMotion) {
      const source = usesFlow ? A : from;
      const small = pyramid('mv', source, w, h, 2), now = draw('lum', { t: small }, target('now', small === source ? w : qw, small === source ? h : qh));
      const before = target('before', now.w, now.h);
      if (!st.have.before) draw('copy', { t: now }, before);
      if (usesMotion) move = pyramid('mm', draw('motion', { now, before }, target('motion', now.w, now.h)).tex, now.w, now.h, 1);
      if (usesFlow) {
        const s = pyramid('fs', draw('grad', { now, before }, target('grad', now.w, now.h)).tex, now.w, now.h, 3);
        const t = pyramid('ft', draw('gradT', { now, before }, target('gradT', now.w, now.h)).tex, now.w, now.h, 3);
        flow = draw('flow', { s, st: t }, target('flow', Math.max(2, now.w >> 1), Math.max(2, now.h >> 1)));
        flow.from = [now.w, now.h];
      }
      draw('copy', { t: now }, before);
      st.have.before = true;
    }

    /* game of life */
    let life = from;
    if (kind === 13) {
      const cell = p.lifeCell * Math.max(w, h) / 720;
      const lw = Math.max(8, Math.round(w / cell)), lh = Math.max(8, Math.round(h / cell));
      let a = target('lifeA', lw, lh, 'b'), b = target('lifeB', lw, lh, 'b');
      if (!st.have.life) { clear(a); st.lifeAt = a; }
      const steps = st.have.life ? Math.round(p.lifeSpeed) : 14;
      for (let i = 0; i < steps; i++) {
        const prev = st.lifeAt === b ? b : a, next = prev === a ? b : a;
        draw('lifeStep', { prev, img: from, frame: st.frame * 8 + i + job.seed, seeding: p.lifeSeed, fade: p.lifeFade }, next);
        st.lifeAt = next;
      }
      st.have.life = true;
      life = st.lifeAt.tex;
    }

    const value = draw('driver', {
      img: from, move, life, kind, scale: p.scale, time: job.time * p.speed * 2, angle: p.angle * Math.PI / 180, warp: p.warp, hue: p.hue / 360,
      loud: job.loud, beat: job.beat, seed: job.seed,
    }, target('value', w, h));
    const threshold = p.threshold - job.loud * p.soundPush * 0.6;
    const m = draw('maskShape', { t: value, threshold, soft: p.softness, invert: p.invert_mask }, target('mask', w, h));
    const amount = p.amount * (1 + job.beat * p.soundPush);

    if (fx === 'pixels') return draw('mixPixels', { a: A, b: B, m, amount: Math.min(1, amount) }, out).tex;
    if (fx === 'push') return draw('push', { a: A, b: B, m: pyramid('pm', m.tex, w, h, 3), amount, angle: p.pushAngle * Math.PI / 180, swirl: p.pushSwirl, other: p.other }, out).tex;
    if (fx === 'detail') {
      const levels = Math.round(p.split);
      const aLow = pyramid('al', A, w, h, levels), bLow = pyramid('bl', B, w, h, levels);
      return draw('detailMix', { a: A, b: B, aLow, bLow, m, amount, other: p.other }, out).tex;
    }
    if (fx === 'colour') {
      const sa = stats(A, w, h).raw, sb = stats(B, w, h).raw;
      return draw('recolour', { a: A, b: B, m, sa, sb, amount: Math.min(1.5, amount), other: p.other, hueTurn: p.hueTurn * Math.PI / 180 }, out).tex;
    }
    if (fx === 'mosaic') {
      const across = Math.round(p.tiles);
      const cols = w >= h ? across : Math.max(4, Math.round(across * w / h)), rows = Math.max(4, Math.round(cols * h / w));
      const bx = Math.round(p.bank), by = Math.max(2, Math.round(p.bank * h / w));
      const want = draw('tileMeans', { t: A, cells: [cols, rows] }, target('want', cols, rows));
      const have = draw('tileMeans', { t: B, cells: [bx, by] }, target('have', bx, by));
      const pick = draw('match', { want, have, variety: p.variety, seed: job.seed, colourWeight: 2 }, target('pick', cols, rows, 'd'));
      return draw('paintTiles', { a: A, b: B, pick, want, have, m, cells: [cols, rows], bank: [bx, by], amount: Math.min(1, amount), tint: p.tint, gap: p.gap }, out).tex;
    }
    if (fx === 'smear') {
      const a = target('feedA', w, h), b = target('feedB', w, h);
      if (!st.have.feed) { draw('copy', { t: B }, a); st.feedAt = a; }
      const prev = st.feedAt, next = prev === a ? b : a;
      draw('smear', { feed: prev, fresh: B, flow, m, flowSize: flow.from, gain: p.smear * amount, refresh: p.refresh, block: p.block * Math.max(w, h) / 720 }, next);
      st.feedAt = next; st.have.feed = true;
      return draw('mixPixels', { a: A, b: next, m, amount: Math.min(1, p.amount) }, out).tex;
    }
    /* fx === 'time': remember the base's recent frames and let the driver pick which one each pixel shows */
    const slots = job.history.slots;
    if (!st.hist || st.slots !== slots) {
      if (st.hist) gl.deleteTexture(st.hist);
      st.hist = gl.createTexture(); st.slots = slots; st.head = -1; st.tick = null;
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, st.hist);
      gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, w, h, slots);
      for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.MIRRORED_REPEAT], [gl.TEXTURE_WRAP_T, gl.MIRRORED_REPEAT]]) gl.texParameteri(gl.TEXTURE_2D_ARRAY, k, v);
    }
    const tick = Math.floor(st.frame / job.history.every);
    if (tick !== st.tick) {
      const rgb = draw('toRgb', { t: A }, target('rgb', w, h, 'b'));
      const first = st.head < 0;
      st.head = (st.head + 1) % slots;
      gl.bindFramebuffer(gl.FRAMEBUFFER, rgb.fb);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, st.hist);
      for (let s = 0; s < (first ? slots : 1); s++) gl.copyTexSubImage3D(gl.TEXTURE_2D_ARRAY, 0, 0, 0, first ? s : st.head, 0, 0, w, h);
      st.tick = tick;
    }
    return draw('timeShift', { hist: st.hist, b: B, m, head: st.head, slots, depth: Math.min(1, amount), other: p.other, rainbow: p.rainbow, blend: p.timeSmooth }, out).tex;
  }

  return {
    canvas, upload, forget, render, newState,
    maxSize: Math.min(4096, gl.getParameter(gl.MAX_TEXTURE_SIZE)),
    release(st) { if (st.hist) gl.deleteTexture(st.hist); st.hist = null; st.slots = 0; },
    lost: () => gl.isContextLost(),
  };
}

return { create };
})();
