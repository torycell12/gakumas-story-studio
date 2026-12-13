using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

// Preserve strand cross sections by distributing a common surface clearance along
// the skinned strand. Each new sample starts from the animation and cloth solution.
internal sealed class HairBodyContact
{
    sealed class Joint
    {
        public Transform bone;
        public float weight,increment,u;
        public Vector3 raw,displayed;
    }
    sealed class Strand
    {
        public Joint[] joints;
        public readonly Vector3[] directions=new Vector3[32];
        public bool left,back;
        public Vector3 shift;
        public float maxOffset,startU;
    }
    sealed class Skin
    {
        readonly SkinnedMeshRenderer skin;
        readonly Mesh baked=new Mesh{name="Hair body contact samples"};
        readonly List<Vector3> points=new List<Vector3>();
        readonly ContactMeshTree[] patches;
        readonly Transform space;
        bool visible;
        internal bool Visible=>skin.enabled && !skin.forceRenderingOff && skin.gameObject.activeInHierarchy;
        public Skin(SkinnedMeshRenderer skin,Transform space,Dictionary<Transform,(int group,float weight,float u)> bindings,int groupCount)
        {
            this.skin=skin;this.space=space;baked.MarkDynamic();Bake();
            var bones=skin.bones;var weights=skin.sharedMesh.boneWeights;var groups=new int[bones.Length];var influence=new float[bones.Length];var progress=new float[bones.Length];
            for(int i=0;i<bones.Length;i++)
            {
                groups[i]=-1;
                for(var b=bones[i];b;b=b.parent)if(bindings.TryGetValue(b,out var joint)){groups[i]=joint.group;influence[i]=joint.weight;progress[i]=joint.u;break;}
            }
            var tris=baked.triangles;patches=new ContactMeshTree[groupCount];
            for(int g=0;g<groupCount;g++)
            {
                float Part(int b,float v)=>groups[b]==g?influence[b]*v:0;
                float ProgressPart(int b,float v)=>groups[b]==g?progress[b]*v:0;
                var mobility=new float[weights.Length];var strandU=new float[weights.Length];var faces=new List<int>();
                for(int i=0;i<weights.Length;i++)
                {
                    var w=weights[i];mobility[i]=Part(w.boneIndex0,w.weight0)+Part(w.boneIndex1,w.weight1)+Part(w.boneIndex2,w.weight2)+Part(w.boneIndex3,w.weight3);
                    strandU[i]=ProgressPart(w.boneIndex0,w.weight0)+ProgressPart(w.boneIndex1,w.weight1)+ProgressPart(w.boneIndex2,w.weight2)+ProgressPart(w.boneIndex3,w.weight3);
                }
                for(int i=0;i<tris.Length;i+=3)
                {
                    int a=tris[i],b=tris[i+1],c=tris[i+2];
                    if(Mathf.Max(mobility[a],Mathf.Max(mobility[b],mobility[c]))<.04f)continue;
                    faces.Add(a);faces.Add(b);faces.Add(c);
                }
                if(faces.Count>0)patches[g]=new ContactMeshTree(faces,points,mobility,strandU);
            }
        }
        void Bake()
        {
            skin.BakeMesh(baked);baked.GetVertices(points);
            var map=space.worldToLocalMatrix*skin.transform.localToWorldMatrix;
            for(int i=0;i<points.Count;i++)points[i]=map.MultiplyPoint3x4(points[i]);
        }
        public void Collect(){visible=Visible;if(!visible)return;Bake();foreach(var patch in patches)patch?.Refit(points);}
        public bool Crosses(int group,ContactMeshTree body,Vector3 move,float startU=-1f)=>visible && patches[group]!=null && patches[group].Crosses(body,move,startU,StartURamp);
        public float MinContactProgress(int group,ContactMeshTree body)=>visible && patches[group]!=null?patches[group].MinContactProgress(body):2f;
        public void Dispose()=>UnityEngine.Object.Destroy(baked);
    }
    const float StartURamp=.24f;
    readonly BodyContactSurface body;
    MeshFilter face;
    ContactMeshTree facialSkin;
    readonly List<Vector3> faceVertices=new List<Vector3>();
    bool faceReady;
    internal void BindFace(MeshFilter displayedFace)
    {
        var mesh=displayedFace.sharedMesh;
        var materials=displayedFace.GetComponent<MeshRenderer>().sharedMaterials;
        var indices=new List<int>();
        for(int i=0;i<Math.Min(mesh.subMeshCount,materials.Length);i++)
        {
            var material=materials[i];
            if(material && (material.name=="m_fce" || material.name.StartsWith("m_fce (",StringComparison.Ordinal)))
                indices.AddRange(mesh.GetTriangles(i));
        }
        if(indices.Count==0)return;
        face=displayedFace;
        mesh.GetVertices(faceVertices);
        facialSkin=new ContactMeshTree(indices,faceVertices);
    }
    void EnsureFace()
    {
        if(facialSkin==null || faceReady)return;
        face.sharedMesh.GetVertices(faceVertices);
        facialSkin.Refit(faceVertices,body.space.worldToLocalMatrix*face.transform.localToWorldMatrix);
        faceReady=true;
    }
    bool CrossesFaceReady(int group,Vector3 shift)
    {
        if(facialSkin==null)return false;
        foreach(var skin in skins)if(skin.Crosses(group,facialSkin,shift))return true;
        return false;
    }
    readonly Strand[] strands;
    readonly Skin[] skins;
    int revision=-1;
    double lastTime=-1;
    bool applied;
    public static HairBodyContact Create(ActorClothPhysics hair,BodyContactSurface body,IEnumerable<Transform> dynamicBones)
    {
        var bones=new HashSet<Transform>(dynamicBones);var groups=new List<Strand>();
        var bindings=new Dictionary<Transform,(int,float,float)>();
        var children=bones.ToLookup(b=>b.parent);
        foreach(var root in bones.Where(b=>!bones.Contains(b.parent) || children[b.parent].Count()!=1))
        {
            if(root.name.Contains("Front") || root.name.Contains("Bangs"))continue;
            var chain=new List<Transform>();float length=0;
            for(var b=root;b;)
            {
                chain.Add(b);var child=children[b].Count()==1?children[b].First():null;
                if(!child)break;length+=Vector3.Distance(body.Point(b),body.Point(child));b=child;
            }
            if(chain.Count<2 || length<(root.name.Contains("Back")?.09f:.22f))continue;
            var joints=new List<Joint>();float distance=0,last=0;
            foreach(var b in chain)
            {
                if(joints.Count>0)distance+=Vector3.Distance(body.Point(joints[joints.Count-1].bone),body.Point(b));
                float u=Mathf.Clamp01(distance/length);
                float w=Mathf.Clamp01(distance/Mathf.Min(length*.45f,.065f));
                joints.Add(new Joint{bone=b,weight=w,increment=w-last,u=u});bindings[b]=(groups.Count,w,u);last=w;
            }
            groups.Add(new Strand{joints=joints.ToArray(),left=root.name.StartsWith("Left",StringComparison.Ordinal),back=root.name.Contains("Back"),maxOffset=Mathf.Min(.065f,length*.28f)});
        }
        if(groups.Count==0)return null;
        var meshes=hair.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(s=>s.enabled && s.sharedMesh && s.sharedMesh.boneWeights.Length==s.sharedMesh.vertexCount);
        return new HairBodyContact(body,groups.ToArray(),meshes.Select(s=>new Skin(s,body.space,bindings,groups.Count)).ToArray());
    }
    readonly Vector3[] pendingShifts;
    readonly bool[] pendingNeedsSearch,pendingFastBlockedHands;
    readonly bool?[] pendingClearAtRest;
    readonly int[] pendingIds;
    HairBodyContact(BodyContactSurface body,Strand[] strands,Skin[] skins)
    {
        this.body=body;this.strands=strands;this.skins=skins;
        int n=strands.Length;
        pendingShifts=new Vector3[n];pendingNeedsSearch=new bool[n];
        pendingFastBlockedHands=new bool[n];pendingClearAtRest=new bool?[n];
        pendingIds=new int[n];
    }
    void Restore()
    {
        if(!applied)return;
        foreach(var strand in strands)foreach(var j in strand.joints)
            if((j.bone.localPosition-j.displayed).sqrMagnitude<1e-12f)j.bone.localPosition=j.raw;
        applied=false;
    }
    internal void Invalidate(){Restore();revision=-1;lastTime=-1;foreach(var strand in strands){strand.shift=Vector3.zero;strand.startU=0f;}}
    public void Dispose(){foreach(var skin in skins)skin.Dispose();}
    bool Hits(int group,Vector3 shift,bool includeHands)
    {
        float startU=shift.sqrMagnitude>0?strands[group].startU:-1f;
        foreach(var mesh in skins)
            if(mesh.Crosses(group,body.obstacles,shift,startU) || (includeHands && mesh.Crosses(group,body.hands,shift,startU)))return true;
        return false;
    }
    bool BlockedCheck(int id,Vector3 shift,bool includeHands,ref bool? clearAtRest,ref bool blockedByHands)
    {
        float startU=shift.sqrMagnitude>0?strands[id].startU:-1f;
        for(int s=0;s<skins.Length;s++)if(skins[s].Crosses(id,body.obstacles,shift,startU))return true;
        if(shift.sqrMagnitude!=0 && facialSkin!=null && (!clearAtRest.HasValue || clearAtRest.Value))
        {
            if(CrossesFaceReady(id,shift))
            {
                if(!clearAtRest.HasValue)clearAtRest=!CrossesFaceReady(id,Vector3.zero);
                if(clearAtRest.Value)return true;
            }
        }
        if(includeHands)for(int s=0;s<skins.Length;s++)
            if(skins[s].Crosses(id,body.hands,shift,startU)){blockedByHands=true;return true;}
        return false;
    }
    bool TryFastClearance(int id,float dt,bool includeHands,ref bool? clearAtRest,ref bool blockedByHands,out Vector3 shift)
    {
        var strand=strands[id];var prior=dt>0?strand.shift:Vector3.zero;float last=prior.magnitude;
        if(!BlockedCheck(id,Vector3.zero,includeHands,ref clearAtRest,ref blockedByHands))
        {
            if(last<1e-5f){shift=Vector3.zero;return true;}
            var release=Vector3.MoveTowards(prior,Vector3.zero,dt*.28f);
            var probe=Vector3.MoveTowards(prior,Vector3.zero,dt*.28f+.003f);
            if(!BlockedCheck(id,probe,includeHands,ref clearAtRest,ref blockedByHands)){shift=release;return true;}
            if(!BlockedCheck(id,prior,includeHands,ref clearAtRest,ref blockedByHands)){shift=prior;return true;}
            if(!BlockedCheck(id,release,includeHands,ref clearAtRest,ref blockedByHands)){shift=release;return true;}
        }
        if(last>.001f)
        {
            if(!BlockedCheck(id,prior,includeHands,ref clearAtRest,ref blockedByHands))
            {
                var probe=Vector3.MoveTowards(prior,Vector3.zero,dt*.20f+.004f);
                if(!BlockedCheck(id,probe,includeHands,ref clearAtRest,ref blockedByHands))
                    {shift=Vector3.MoveTowards(prior,Vector3.zero,dt*.20f);return true;}
                shift=prior;return true;
            }
            var dir=prior/last;
            float maxRange=includeHands?Mathf.Min(.045f,strand.maxOffset):strand.maxOffset;
            float maxExt=Mathf.Min(maxRange,last+.008f);
            if(maxExt>last && !BlockedCheck(id,dir*maxExt,includeHands,ref clearAtRest,ref blockedByHands))
            {
                float lo=last,hi=maxExt;
                for(int j=0;j<3;j++){float mid=(lo+hi)*.5f;if(BlockedCheck(id,dir*mid,includeHands,ref clearAtRest,ref blockedByHands))lo=mid;else hi=mid;}
                shift=dir*Mathf.Min(maxRange,hi+.0012f);
                return true;
            }
        }
        shift=prior;
        return false;
    }
    Vector3 DampTransition(int id,float dt,Vector3 prior,Vector3 target,ref bool? clearAtRest)
    {
        if(dt<=0)return target;
        float stepCap=Mathf.Max(.006f,dt*.60f);
        if((target-prior).sqrMagnitude<=stepCap*stepCap)return target;
        var clamped=Vector3.MoveTowards(prior,target,stepCap);
        bool dummy=false;
        if(!BlockedCheck(id,clamped,false,ref clearAtRest,ref dummy))return clamped;
        var faster=Vector3.MoveTowards(prior,target,Mathf.Max(.012f,dt*1.2f));
        if(!BlockedCheck(id,faster,false,ref clearAtRest,ref dummy))return faster;
        if(prior.sqrMagnitude>0 && !BlockedCheck(id,prior,false,ref clearAtRest,ref dummy))return prior;
        return faster;
    }
    Vector3 SearchClearance(int id,float dt,bool includeHands,Vector3 forward,Vector3 right,Vector3 bend,ref bool? clearAtRest,ref bool blockedByHands,out bool resolved)
    {
        resolved=true;
        var strand=strands[id];var prior=dt>0?strand.shift:Vector3.zero;float last=prior.magnitude;
        var dirs=strand.directions;
        var front=forward*(strand.back?-1:1);var outward=right*(strand.left?-1:1);
        var up=Vector3.Cross(forward,right).normalized;
        dirs[0]=last>.001f?prior/last:bend;dirs[1]=bend;dirs[2]=-bend;
        dirs[3]=front;dirs[4]=-front;dirs[5]=outward;dirs[6]=(outward+front).normalized;
        dirs[7]=(outward-up*.35f).normalized;dirs[8]=(front-up*.35f).normalized;
        int count=9;
        foreach(int y in new[]{0,-1,1})for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)
        {
            if(x==0 && y==0 && z==0)continue;
            var dir=(x*outward+y*up+z*front).normalized;bool duplicate=false;
            for(int k=0;k<count;k++)if(Vector3.Dot(dirs[k],dir)>.995f){duplicate=true;break;}
            if(!duplicate)dirs[count++]=dir;
        }
        // Follow the previous contact around the moving cuff before considering
        // a different side. A shorter displacement from the raw pose can otherwise
        // move a strand across an entire arm in a single displayed frame.
        float maxRange=includeHands?Mathf.Min(.045f,strand.maxOffset):strand.maxOffset;
        if(last>.001f)
        {
            for(int upPass=0;upPass<2;upPass++)
            {
                for(float delta=.006f;delta<maxRange+.006f;delta+=.008f)for(int i=0;i<count;i++)
                {
                    if(upPass==0 && Vector3.Dot(dirs[i],up)>.08f)continue;
                    var candidate=Vector3.ClampMagnitude(prior+dirs[i]*delta,maxRange);
                    if(!BlockedCheck(id,candidate,includeHands,ref clearAtRest,ref blockedByHands))return DampTransition(id,dt,prior,candidate,ref clearAtRest);
                }
            }
        }
        const float step=.012f;
        for(int upPass=0;upPass<2;upPass++)
        {
            for(float radius=step;radius<maxRange+step;radius+=step)
            {
                float r=Mathf.Min(radius,maxRange);
                for(int i=0;i<count;i++)
                {
                    var dir=dirs[i];if(dir.sqrMagnitude<.5f || (i==1 && last<=.001f))continue;
                    if(upPass==0 && Vector3.Dot(dir,up)>.08f)continue;
                    if(BlockedCheck(id,dir*r,includeHands,ref clearAtRest,ref blockedByHands))continue;
                    float low=Mathf.Max(0,r-step),high=r;
                    for(int j=0;j<3;j++){float mid=(low+high)*.5f;if(BlockedCheck(id,dir*mid,includeHands,ref clearAtRest,ref blockedByHands))low=mid;else high=mid;}
                    var result=dir*Mathf.Min(r,high+.0015f);
                    if(dt>0 && last>.001f){var smooth=Vector3.MoveTowards(prior,result,dt*.60f);if(!BlockedCheck(id,smooth,includeHands,ref clearAtRest,ref blockedByHands))return smooth;}
                    var chosen=BlockedCheck(id,result,includeHands,ref clearAtRest,ref blockedByHands)?dir*r:result;
                    return DampTransition(id,dt,prior,chosen,ref clearAtRest);
                }
            }
        }
        resolved=false;
        if(prior.sqrMagnitude==0 || facialSkin==null)return prior;
        if(clearAtRest.HasValue && !clearAtRest.Value)return prior;
        if(CrossesFaceReady(id,prior))
        {
            if(!clearAtRest.HasValue)clearAtRest=!CrossesFaceReady(id,Vector3.zero);
            if(clearAtRest.Value)return Vector3.zero;
        }
        return prior;
    }
    Vector3 SolveSlowStrand(int id,float dt,Vector3 forward,Vector3 right,Vector3 bend)
    {
        bool? clearAtRest=pendingClearAtRest[id];
        bool blockedByHands=pendingFastBlockedHands[id];
        var shift=SearchClearance(id,dt,true,forward,right,bend,ref clearAtRest,ref blockedByHands,out bool resolved);
        // Fingers can enclose hair at its pinned root. If no displacement clears
        // every finger, still keep the strand outside the sleeve and the body.
        if(!resolved && blockedByHands)
        {
            bool dummy=false;
            if(!TryFastClearance(id,dt,false,ref clearAtRest,ref dummy,out shift))
                shift=SearchClearance(id,dt,false,forward,right,bend,ref clearAtRest,ref dummy,out _);
        }
        return shift;
    }
    public void SetDisplay(bool enabled,int frame,double clock)
    {
        if(!enabled){Invalidate();return;}
        if(frame>=0 && revision==frame)return;
        Restore();if(!Array.Exists(skins,s=>s.Visible) || !body.PrepareHair())return;
        faceReady=false;
        foreach(var mesh in skins)mesh.Collect();
        if(facialSkin!=null)EnsureFace();
        bool continuous=lastTime>=0 && clock>lastTime && clock-lastTime<=.25;
        float dt=continuous?(float)(clock-lastTime):0;
        for(int i=0;i<strands.Length;i++)
        {
            float hitU=2f;
            if(Hits(i,Vector3.zero,true))
                foreach(var mesh in skins)
                {
                    hitU=Mathf.Min(hitU,mesh.MinContactProgress(i,body.obstacles));
                    hitU=Mathf.Min(hitU,mesh.MinContactProgress(i,body.hands));
                }
            if(hitU<=1f)
            {
                float targetStart=Mathf.Clamp(hitU-StartURamp,0f,.72f);
                if(dt<=0 || strands[i].shift.sqrMagnitude<1e-10f || targetStart<strands[i].startU)
                    strands[i].startU=targetStart;
                else
                    strands[i].startU=Mathf.MoveTowards(strands[i].startU,targetStart,dt*1.5f);
            }
            else if(strands[i].shift.sqrMagnitude<1e-10f)
                strands[i].startU=0f;
        }
        int pendingCount=0;
        for(int i=0;i<strands.Length;i++)
        {
            bool? clearAtRest=null;bool blockedByHands=false;
            if(TryFastClearance(i,dt,true,ref clearAtRest,ref blockedByHands,out var shift))
            {
                pendingNeedsSearch[i]=false;pendingShifts[i]=shift;
            }
            else
            {
                pendingNeedsSearch[i]=true;pendingClearAtRest[i]=clearAtRest;pendingFastBlockedHands[i]=blockedByHands;
                pendingIds[pendingCount++]=i;
            }
        }
        if(pendingCount>0)
        {
            var forward=body.Forward;var right=body.Right;
            var bendLeft=body.BendNormal(true);var bendRight=body.BendNormal(false);
            if(pendingCount==1)
            {
                int id=pendingIds[0];
                pendingShifts[id]=SolveSlowStrand(id,dt,forward,right,strands[id].left?bendLeft:bendRight);
            }
            else
            {
                Parallel.For(0,pendingCount,p=>{
                    int id=pendingIds[p];
                    pendingShifts[id]=SolveSlowStrand(id,dt,forward,right,strands[id].left?bendLeft:bendRight);
                });
            }
        }
        for(int i=0;i<strands.Length;i++)
        {
            var strand=strands[i];strand.shift=pendingShifts[i];
            var move=body.space.TransformVector(strand.shift);
            float prevW=0f;
            foreach(var j in strand.joints)
            {
                j.raw=j.bone.localPosition;
                float effW=j.weight;
                if(strand.startU>0f)
                {
                    float t=Mathf.Clamp01((j.u-strand.startU)/StartURamp);
                    effW*=t*t*(3f-2f*t);
                }
                effW=Mathf.Max(prevW,effW);
                float inc=effW-prevW;
                if(inc>1e-6f)j.bone.position+=move*inc;
                j.displayed=j.bone.localPosition;
                prevW=effW;
            }
        }
        applied=true;lastTime=clock;revision=frame;
    }
}
