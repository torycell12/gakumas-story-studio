using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

// Fixed topology, refitted to the displayed pose. Node weight ranges bound a
// strand's tapered displacement without rebuilding the tree for every trial.
internal sealed class ContactMeshTree
{
    struct Face {public int a,b,c;public Vector3 centroid;public float loX,loY,loZ,hiX,hiY,hiZ;}
    struct Witness {public ContactMeshTree target;public int moving,fixedFace;}
    readonly Witness[] witnesses=new Witness[4];
    int witnessCursor;
    struct Node {public int start,count,left,right;public float loX,loY,loZ,hiX,hiY,hiZ,wMin,wMax,pMin,pMax;}
    readonly Face[] faces;
    readonly Node[] nodes;
    readonly Vector3[] points;
    readonly float[] weights,progress;
    readonly int[] source;
    int[] stackA=new int[128],stackB=new int[128];
    int allocated;
    internal ContactMeshTree(IList<int> indices,IList<Vector3> bind,float[] mobility=null,float[] strandProgress=null)
    {
        source=indices.Distinct().ToArray();var remap=new int[bind.Count];
        points=new Vector3[source.Length];weights=new float[source.Length];
        if(strandProgress!=null)progress=new float[source.Length];
        for(int i=0;i<source.Length;i++){int id=source[i];remap[id]=i;points[i]=bind[id];weights[i]=mobility==null?0:mobility[id];if(progress!=null)progress[i]=strandProgress[id];}
        faces=new Face[indices.Count/3];nodes=new Node[Math.Max(1,2*Mathf.NextPowerOfTwo((faces.Length+5)/6)-1)];
        for(int i=0;i<faces.Length;i++)
        {
            int a=remap[indices[3*i]],b=remap[indices[3*i+1]],c=remap[indices[3*i+2]];
            faces[i]=new Face{a=a,b=b,c=c,centroid=(points[a]+points[b]+points[c])/3};
        }
        if(faces.Length>0){Split(0,faces.Length);Bounds();}
    }
    int Split(int start,int count)
    {
        int id=allocated++;var node=new Node{start=start,count=count,left=-1,right=-1,wMin=1,pMin=1};
        if(count>6)
        {
            var lo=faces[start].centroid;var hi=lo;
            for(int i=start+1;i<start+count;i++){lo=Vector3.Min(lo,faces[i].centroid);hi=Vector3.Max(hi,faces[i].centroid);}
            var size=hi-lo;int axis=size.x>size.y?(size.x>size.z?0:2):(size.y>size.z?1:2);
            Array.Sort(faces,start,count,Comparer<Face>.Create((a,b)=>a.centroid[axis].CompareTo(b.centroid[axis])));
            node.left=Split(start,count/2);node.right=Split(start+count/2,count-count/2);
            node.wMin=Mathf.Min(nodes[node.left].wMin,nodes[node.right].wMin);node.wMax=Mathf.Max(nodes[node.left].wMax,nodes[node.right].wMax);
            node.pMin=Mathf.Min(nodes[node.left].pMin,nodes[node.right].pMin);node.pMax=Mathf.Max(nodes[node.left].pMax,nodes[node.right].pMax);
        }
        else for(int i=start;i<start+count;i++)
        {
            var f=faces[i];node.wMin=Mathf.Min(node.wMin,Mathf.Min(weights[f.a],Mathf.Min(weights[f.b],weights[f.c])));
            node.wMax=Mathf.Max(node.wMax,Mathf.Max(weights[f.a],Mathf.Max(weights[f.b],weights[f.c])));
            if(progress!=null)
            {
                node.pMin=Mathf.Min(node.pMin,Mathf.Min(progress[f.a],Mathf.Min(progress[f.b],progress[f.c])));
                node.pMax=Mathf.Max(node.pMax,Mathf.Max(progress[f.a],Mathf.Max(progress[f.b],progress[f.c])));
            }
        }
        nodes[id]=node;return id;
    }
    internal void Refit(IList<Vector3> pose)
    {
        for(int i=0;i<points.Length;i++)points[i]=pose[source[i]];Bounds();
    }
    internal void Refit(IList<Vector3> pose,Matrix4x4 toSpace)
    {
        for(int i=0;i<points.Length;i++)points[i]=toSpace.MultiplyPoint3x4(pose[source[i]]);
        Bounds();
    }
    void Bounds()
    {
        for(int i=allocated-1;i>=0;i--)
        {
            ref var n=ref nodes[i];
            if(n.left>=0)
            {
                ref var l=ref nodes[n.left];ref var r=ref nodes[n.right];
                n.loX=l.loX<r.loX?l.loX:r.loX;n.loY=l.loY<r.loY?l.loY:r.loY;n.loZ=l.loZ<r.loZ?l.loZ:r.loZ;
                n.hiX=l.hiX>r.hiX?l.hiX:r.hiX;n.hiY=l.hiY>r.hiY?l.hiY:r.hiY;n.hiZ=l.hiZ>r.hiZ?l.hiZ:r.hiZ;
                continue;
            }
            float nloX=float.PositiveInfinity,nloY=float.PositiveInfinity,nloZ=float.PositiveInfinity;
            float nhiX=float.NegativeInfinity,nhiY=float.NegativeInfinity,nhiZ=float.NegativeInfinity;
            for(int k=n.start;k<n.start+n.count;k++)
            {
                ref var f=ref faces[k];var a=points[f.a];var b=points[f.b];var c=points[f.c];
                float floX=a.x<b.x?(a.x<c.x?a.x:c.x):(b.x<c.x?b.x:c.x);
                float floY=a.y<b.y?(a.y<c.y?a.y:c.y):(b.y<c.y?b.y:c.y);
                float floZ=a.z<b.z?(a.z<c.z?a.z:c.z):(b.z<c.z?b.z:c.z);
                float fhiX=a.x>b.x?(a.x>c.x?a.x:c.x):(b.x>c.x?b.x:c.x);
                float fhiY=a.y>b.y?(a.y>c.y?a.y:c.y):(b.y>c.y?b.y:c.y);
                float fhiZ=a.z>b.z?(a.z>c.z?a.z:c.z):(b.z>c.z?b.z:c.z);
                f.loX=floX;f.loY=floY;f.loZ=floZ;f.hiX=fhiX;f.hiY=fhiY;f.hiZ=fhiZ;
                if(floX<nloX)nloX=floX;if(floY<nloY)nloY=floY;if(floZ<nloZ)nloZ=floZ;
                if(fhiX>nhiX)nhiX=fhiX;if(fhiY>nhiY)nhiY=fhiY;if(fhiZ>nhiZ)nhiZ=fhiZ;
            }
            n.loX=nloX;n.loY=nloY;n.loZ=nloZ;n.hiX=nhiX;n.hiY=nhiY;n.hiZ=nhiZ;
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    float AttenuatedWeight(int vertex,float startU,float ramp)
    {
        float w=weights[vertex];
        if(startU<=0f || progress==null)return w;
        float t=Mathf.Clamp01((progress[vertex]-startU)/ramp);
        return w*(t*t*(3f-2f*t));
    }
    internal float MinContactProgress(ContactMeshTree target)
    {
        if(allocated==0 || target.allocated==0 || progress==null)return 2f;
        float best=2f;
        var tNodes=target.nodes;var tFaces=target.faces;var tPoints=target.points;
        int sp=0;stackA[sp]=0;stackB[sp]=0;sp++;
        while(sp>0)
        {
            sp--;
            int i=stackA[sp],j=stackB[sp];
            ref var a=ref nodes[i];ref var b=ref tNodes[j];
            if(a.pMin>=best || a.loX>b.hiX || a.hiX<b.loX || a.loY>b.hiY || a.hiY<b.loY || a.loZ>b.hiZ || a.hiZ<b.loZ)continue;
            if(b.left>=0 && (a.left<0 || b.count>a.count))
            {
                if(sp+2>stackA.Length){Array.Resize(ref stackA,stackA.Length*2);Array.Resize(ref stackB,stackB.Length*2);}
                stackA[sp]=i;stackB[sp]=b.right;sp++;
                stackA[sp]=i;stackB[sp]=b.left;sp++;
                continue;
            }
            if(a.left>=0)
            {
                if(sp+2>stackA.Length){Array.Resize(ref stackA,stackA.Length*2);Array.Resize(ref stackB,stackB.Length*2);}
                stackA[sp]=a.right;stackB[sp]=j;sp++;
                stackA[sp]=a.left;stackB[sp]=j;sp++;
                continue;
            }
            float bloX=b.loX,bloY=b.loY,bloZ=b.loZ,bhiX=b.hiX,bhiY=b.hiY,bhiZ=b.hiZ;
            int bStart=b.start,bEnd=bStart+b.count;
            for(int k=a.start;k<a.start+a.count;k++)
            {
                ref var f=ref faces[k];
                float fp=Mathf.Min(progress[f.a],Mathf.Min(progress[f.b],progress[f.c]));
                if(fp>=best)continue;
                if(f.loX>bhiX || f.hiX<bloX || f.loY>bhiY || f.hiY<bloY || f.loZ>bhiZ || f.hiZ<bloZ)continue;
                var va=points[f.a];var vb=points[f.b];var vc=points[f.c];
                for(int l=bStart;l<bEnd;l++)
                {
                    ref var g=ref tFaces[l];
                    if(f.loX>g.hiX || f.hiX<g.loX || f.loY>g.hiY || f.hiY<g.loY || f.loZ>g.hiZ || f.hiZ<g.loZ)continue;
                    var ga=tPoints[g.a];var gb=tPoints[g.b];var gc=tPoints[g.c];
                    if(Cuts(va.x,va.y,va.z,vb.x,vb.y,vb.z,vc.x,vc.y,vc.z,ga.x,ga.y,ga.z,gb.x,gb.y,gb.z,gc.x,gc.y,gc.z))
                    {
                        best=fp;break;
                    }
                }
            }
        }
        return best;
    }
    internal bool Crosses(ContactMeshTree target,Vector3 move,float startU=-1f,float ramp=.24f)
    {
        if(allocated==0 || target.allocated==0)return false;
        bool clipped=startU>0f && progress!=null;
        // Keep one witness per recent target (obstacles, hands, facialSkin) so targets never evict each other.
        for(int i=0;i<witnesses.Length;i++)
        {
            ref var w=ref witnesses[i];
            if(w.target!=target || w.moving<0)continue;
            var f=faces[w.moving];var g=target.faces[w.fixedFace];
            if(clipped && Mathf.Max(progress[f.a],Mathf.Max(progress[f.b],progress[f.c]))<=startU)break;
            float wa=clipped?AttenuatedWeight(f.a,startU,ramp):weights[f.a];
            float wb=clipped?AttenuatedWeight(f.b,startU,ramp):weights[f.b];
            float wc=clipped?AttenuatedWeight(f.c,startU,ramp):weights[f.c];
            var pa=points[f.a];var pb=points[f.b];var pc=points[f.c];
            var ga=target.points[g.a];var gb=target.points[g.b];var gc=target.points[g.c];
            if(Cuts(pa.x+move.x*wa,pa.y+move.y*wa,pa.z+move.z*wa,
                    pb.x+move.x*wb,pb.y+move.y*wb,pb.z+move.z*wb,
                    pc.x+move.x*wc,pc.y+move.y*wc,pc.z+move.z*wc,
                    ga.x,ga.y,ga.z,gb.x,gb.y,gb.z,gc.x,gc.y,gc.z))
                return true;
            break;
        }
        return VisitIter(target,move,clipped?startU:-1f,ramp);
    }
    void RecordWitness(ContactMeshTree target,int moving,int fixedFace)
    {
        for(int i=0;i<witnesses.Length;i++)if(witnesses[i].target==target){witnesses[i].moving=moving;witnesses[i].fixedFace=fixedFace;return;}
        for(int i=0;i<witnesses.Length;i++)if(witnesses[i].target==null){witnesses[i]=new Witness{target=target,moving=moving,fixedFace=fixedFace};return;}
        witnesses[witnessCursor]=new Witness{target=target,moving=moving,fixedFace=fixedFace};
        witnessCursor=(witnessCursor+1)%witnesses.Length;
    }
    bool VisitIter(ContactMeshTree target,Vector3 move,float startU,float ramp)
    {
        bool clipped=startU>0f && progress!=null;
        float mx=move.x,my=move.y,mz=move.z;
        float negX=mx<0?mx:0,negY=my<0?my:0,negZ=mz<0?mz:0;
        float posX=mx>0?mx:0,posY=my>0?my:0,posZ=mz>0?mz:0;
        var tNodes=target.nodes;var tFaces=target.faces;var tPoints=target.points;
        int sp=0;stackA[sp]=0;stackB[sp]=0;sp++;
        while(sp>0)
        {
            sp--;
            int i=stackA[sp],j=stackB[sp];
            ref var a=ref nodes[i];ref var b=ref tNodes[j];
            if(clipped && a.pMax<=startU)continue;
            float wMin=clipped?0f:a.wMin;
            if(a.loX+negX*a.wMax+posX*wMin>b.hiX || a.hiX+posX*a.wMax+negX*wMin<b.loX ||
               a.loY+negY*a.wMax+posY*wMin>b.hiY || a.hiY+posY*a.wMax+negY*wMin<b.loY ||
               a.loZ+negZ*a.wMax+posZ*wMin>b.hiZ || a.hiZ+posZ*a.wMax+negZ*wMin<b.loZ)continue;
            if(b.left>=0 && (a.left<0 || b.count>a.count))
            {
                if(sp+2>stackA.Length){Array.Resize(ref stackA,stackA.Length*2);Array.Resize(ref stackB,stackB.Length*2);}
                stackA[sp]=i;stackB[sp]=b.right;sp++;
                stackA[sp]=i;stackB[sp]=b.left;sp++;
                continue;
            }
            if(a.left>=0)
            {
                if(sp+2>stackA.Length){Array.Resize(ref stackA,stackA.Length*2);Array.Resize(ref stackB,stackB.Length*2);}
                stackA[sp]=a.right;stackB[sp]=j;sp++;
                stackA[sp]=a.left;stackB[sp]=j;sp++;
                continue;
            }
            float bloX=b.loX,bloY=b.loY,bloZ=b.loZ,bhiX=b.hiX,bhiY=b.hiY,bhiZ=b.hiZ;
            int bStart=b.start,bEnd=bStart+b.count;
            for(int k=a.start;k<a.start+a.count;k++)
            {
                ref var f=ref faces[k];
                if(clipped && Mathf.Max(progress[f.a],Mathf.Max(progress[f.b],progress[f.c]))<=startU)continue;
                float wa=clipped?AttenuatedWeight(f.a,startU,ramp):weights[f.a];
                float wb=clipped?AttenuatedWeight(f.b,startU,ramp):weights[f.b];
                float wc=clipped?AttenuatedWeight(f.c,startU,ramp):weights[f.c];
                var va=points[f.a];var vb=points[f.b];var vc=points[f.c];
                float px=va.x+mx*wa,py=va.y+my*wa,pz=va.z+mz*wa;
                float qx=vb.x+mx*wb,qy=vb.y+my*wb,qz=vb.z+mz*wb;
                float rx=vc.x+mx*wc,ry=vc.y+my*wc,rz=vc.z+mz*wc;
                float loX=px<qx?(px<rx?px:rx):(qx<rx?qx:rx);
                float hiX=px>qx?(px>rx?px:rx):(qx>rx?qx:rx);
                if(loX>bhiX || hiX<bloX)continue;
                float loY=py<qy?(py<ry?py:ry):(qy<ry?qy:ry);
                float hiY=py>qy?(py>ry?py:ry):(qy>ry?qy:ry);
                if(loY>bhiY || hiY<bloY)continue;
                float loZ=pz<qz?(pz<rz?pz:rz):(qz<rz?qz:rz);
                float hiZ=pz>qz?(pz>rz?pz:rz):(qz>rz?qz:rz);
                if(loZ>bhiZ || hiZ<bloZ)continue;
                for(int l=bStart;l<bEnd;l++)
                {
                    ref var g=ref tFaces[l];
                    if(loX>g.hiX || hiX<g.loX || loY>g.hiY || hiY<g.loY || loZ>g.hiZ || hiZ<g.loZ)continue;
                    var ga=tPoints[g.a];var gb=tPoints[g.b];var gc=tPoints[g.c];
                    if(Cuts(px,py,pz,qx,qy,qz,rx,ry,rz,ga.x,ga.y,ga.z,gb.x,gb.y,gb.z,gc.x,gc.y,gc.z))
                    {
                        RecordWitness(target,k,l);
                        return true;
                    }
                }
            }
        }
        return false;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool Straddles(float a,float b,float c)=>(a<0||b<0||c<0) && (a>0||b>0||c>0);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Range(float a,float b,float c,float da,float db,float dc,out float lo,out float hi)
    {
        float x,y;
        if((da<0)==(db<0)){float t1=dc/(dc-da),t2=dc/(dc-db);x=c+(a-c)*t1;y=c+(b-c)*t2;}
        else if((da<0)==(dc<0)){float t1=db/(db-da),t2=db/(db-dc);x=b+(a-b)*t1;y=b+(c-b)*t2;}
        else{float t1=da/(da-db),t2=da/(da-dc);x=a+(b-a)*t1;y=a+(c-a)*t2;}
        if(x<y){lo=x;hi=y;}else{lo=y;hi=x;}
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool Cuts(float ax,float ay,float az,float bx,float by,float bz,float cx,float cy,float cz,
                     float xx,float xy,float xz,float yx,float yy,float yz,float zx,float zy,float zz)
    {
        float abx=bx-ax,aby=by-ay,abz=bz-az,acx=cx-ax,acy=cy-ay,acz=cz-az;
        float nx=aby*acz-abz*acy,ny=abz*acx-abx*acz,nz=abx*acy-aby*acx;
        float dx=(xx-ax)*nx+(xy-ay)*ny+(xz-az)*nz;
        float dy=(yx-ax)*nx+(yy-ay)*ny+(yz-az)*nz;
        float dz=(zx-ax)*nx+(zy-ay)*ny+(zz-az)*nz;
        if(!Straddles(dx,dy,dz))return false;
        float yxx=yx-xx,yxy=yy-xy,yxz=yz-xz,zxx=zx-xx,zxy=zy-xy,zxz=zz-xz;
        float mx=yxy*zxz-yxz*zxy,my=yxz*zxx-yxx*zxz,mz=yxx*zxy-yxy*zxx;
        float da=(ax-xx)*mx+(ay-xy)*my+(az-xz)*mz;
        float db=(bx-xx)*mx+(by-xy)*my+(bz-xz)*mz;
        float dc=(cx-xx)*mx+(cy-xy)*my+(cz-xz)*mz;
        if(!Straddles(da,db,dc))return false;
        float lx=Math.Abs(ny*mz-nz*my),ly=Math.Abs(nz*mx-nx*mz),lz=Math.Abs(nx*my-ny*mx);
        float l1,h1,l2,h2;
        if(lx>ly && lx>lz){Range(ax,bx,cx,da,db,dc,out l1,out h1);Range(xx,yx,zx,dx,dy,dz,out l2,out h2);}
        else if(ly>lz){Range(ay,by,cy,da,db,dc,out l1,out h1);Range(xy,yy,zy,dx,dy,dz,out l2,out h2);}
        else{Range(az,bz,cz,da,db,dc,out l1,out h1);Range(xz,yz,zz,dx,dy,dz,out l2,out h2);}
        return (h1<h2?h1:h2)-(l1>l2?l1:l2)>1e-6f;
    }
}
