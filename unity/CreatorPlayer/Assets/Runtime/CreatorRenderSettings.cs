using System;

// 皮肤 matcap 主光。direction 是方向向量（不是世界里的灯），followCamera 让光跟着相机旋转。
[Serializable]
public sealed class CreatorKeyLight {
    public float[] direction;
    public bool followCamera;
}

[Serializable]
public sealed class CreatorRenderSettings {
    public float eyeHighlight=1,directLight=1,indirectLight=.85f,emission=1;
    public bool shadows=true,decals=true,ao=true,reflections=true,reflectionProbes=true,ssr=false,bloom=true;
    public float aoStrength=.5f,aoRadius=.5f,reflectionIntensity=1,reflectionSmoothness=.6f,ssrDistance=25,ssrThickness=.2f;
    public int ssrQuality=1,tonemapping=1,antialiasing=2;
    // Keep the existing 0/1/2 project values: None, FXAA, SMAA High.
    public int MsaaSamples=>antialiasing==3?2:antialiasing==4||antialiasing==6?4:antialiasing==5?8:1;
    public bool UsesSmaa=>antialiasing==2||antialiasing==6;
    public float exposure=0,bloomIntensity=.15f,bloomThreshold=1;
    public bool mainLightOverride;
    public float mainLightIntensity=3f;
    public float[] mainLightRotation,mainLightColor;
    public CreatorKeyLight keyLight;
    static bool Range(float v,float lo,float hi)=>!float.IsNaN(v)&&!float.IsInfinity(v)&&v>=lo&&v<=hi;
    static bool VectorOk(float[] v,int len,float lo,float hi)=>v==null||(v.Length==len&&Array.TrueForAll(v,x=>Range(x,lo,hi)));
    static bool KeyLightOk(CreatorKeyLight k){
        if(k==null)return true;
        if(k.direction==null)return true;
        if(k.direction.Length!=3)return false;
        foreach(var v in k.direction)if(!Range(v,-1.01f,1.01f))return false;
        return !(k.direction[0]==0&&k.direction[1]==0&&k.direction[2]==0);
    }
    public void Validate(){
        if(!Range(eyeHighlight,0,3)||!Range(directLight,0,3)||!Range(indirectLight,0,3)||!Range(emission,0,3)||!Range(aoStrength,0,1)||!Range(aoRadius,.05f,2)||!Range(reflectionIntensity,0,2)||!Range(reflectionSmoothness,0,.99f)||!Range(ssrDistance,1,100)||!Range(ssrThickness,.01f,1)||ssrQuality<0||ssrQuality>2||tonemapping<0||tonemapping>2||antialiasing<0||antialiasing>6||!Range(exposure,-4,4)||!Range(bloomIntensity,0,2)||!Range(bloomThreshold,0,5)||!Range(mainLightIntensity,0,20)||!(VectorOk(mainLightRotation,3,-3600,3600)||VectorOk(mainLightRotation,4,-1.01f,1.01f))||!VectorOk(mainLightColor,3,0,10)||!KeyLightOk(keyLight))throw new Exception("渲染参数无效");
    }
}
