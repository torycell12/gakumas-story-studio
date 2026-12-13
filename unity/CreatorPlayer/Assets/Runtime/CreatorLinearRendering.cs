using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Integrates the validated static research passes. Lighting and post are still
// approximations; the original game runtime components are not present.
public sealed class CreatorLinearRendering : IDisposable {
    readonly CreatorSceneLightingFeature sceneFeature;
    readonly Camera camera;
    readonly Volume volume;
    readonly VolumeProfile profile;
    readonly Tonemapping tone;
    readonly Bloom bloom;
    readonly ColorAdjustments colorAdjustments;
    CreatorRenderSettings settings=new CreatorRenderSettings();
    public CreatorRenderSettings Settings=>settings;
    readonly Light fallbackLight;
    readonly Quaternion defaultFallbackRotation;
    readonly Color defaultFallbackColor;
    readonly float defaultFallbackIntensity;
    Light sceneLight;
    // Diagnostic switches for the fixed preview light that lights the actor in 2D mode.
    public bool previewOff;
    public Quaternion? previewRotationOverride;
    bool is2D,sceneVisible=true,separate2DBackground;
    // 皮肤主光：matcap 方向向量。followCamera 打开时每帧乘相机旋转，人物相对光角恒定。
    Vector3 keyLightBase=new Vector3(.2f,.8f,.5f);
    bool keyLightBaseReady;
    // Player 启动时写入的皮肤主光颜色（含 CREATOR_MATCAP_COLOR 覆盖），强度在其上相乘。
    Color keyLightColorBase=Color.white;
    // Diagnostic only: the actor reads Shader globals that this class never refreshes, so a
    // lighting change can only come from elsewhere. Dump every candidate in one line.
    public string Diagnostics {
        get {
            var fb=fallbackLight;
            System.Func<float,string> f=x=>x.ToString("F3",System.Globalization.CultureInfo.InvariantCulture);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "sceneLight={0} fbEn={1} fbInt={2} fbFwd=({3},{4},{5}) featActive={6} featDir=({7},{8},{9}) featDirect={10} is2D={11}",
                sceneLight?sceneLight.name:"-",fb?(fb.enabled?1:0):-1,fb?f(fb.intensity):"0",
                fb?f(fb.transform.forward.x):"0",fb?f(fb.transform.forward.y):"0",fb?f(fb.transform.forward.z):"0",
                sceneFeature.isActive?1:0,f(sceneFeature.lightDirection.x),f(sceneFeature.lightDirection.y),f(sceneFeature.lightDirection.z),
                f(sceneFeature.directStrength),is2D?1:0);
        }
    }
    public CreatorLinearRendering(Camera camera,CreatorSceneLightingFeature feature,Light fallbackLight,AssetBundle shaders) {
        this.camera=camera;sceneFeature=feature;this.fallbackLight=fallbackLight;
        var startColor=Shader.GetGlobalColor("_MatCapLightColor");if(startColor.r>0||startColor.g>0||startColor.b>0)keyLightColorBase=startColor;
        if(fallbackLight){defaultFallbackRotation=fallbackLight.transform.rotation;defaultFallbackColor=fallbackLight.color;defaultFallbackIntensity=fallbackLight.intensity;}
        else{defaultFallbackRotation=Quaternion.identity;defaultFallbackColor=Color.white;defaultFallbackIntensity=1f;}
        ConfigureCamera(camera);
        var native=shaders.LoadAllAssets<Shader>();
        sceneFeature.originalShader=native.FirstOrDefault(s=>s.name=="Hidden/Campus/StencilDeferred");
        sceneFeature.aoShader=native.FirstOrDefault(s=>s.name=="Hidden/VL/ScreenSpaceAmbientOcclusion");
        sceneFeature.targetCameraName="";sceneFeature.SetActive(false);
        volume=new GameObject("Creator Linear Post").AddComponent<Volume>();SceneManager.MoveGameObjectToScene(volume.gameObject,camera.gameObject.scene);
        volume.isGlobal=true;volume.priority=10000;profile=ScriptableObject.CreateInstance<VolumeProfile>();volume.sharedProfile=profile;
        tone=profile.Add<Tonemapping>(true);tone.mode.Override(TonemappingMode.Neutral);
        bloom=profile.Add<Bloom>(true);bloom.threshold.Override(1f);bloom.intensity.Override(.15f);
        colorAdjustments=profile.Add<ColorAdjustments>(true);colorAdjustments.postExposure.Override(0);
        Shader.SetGlobalVector("_GlobalLightParameter",Vector4.zero);Shader.SetGlobalColor("_VLEyeSpecColor",Color.black);
        foreach(var n in new[]{"_VLFogParams","_VLFogSphere","_VLFogColor","_VLFogSphereColor"})Shader.SetGlobalVector(n,Vector4.zero);
        RenderPipelineManager.beginCameraRendering += RenderHairShadows;
    }
    void RenderHairShadows(ScriptableRenderContext context,Camera target) => ActorHairShadow.Render(context,target,settings.shadows);
    public static void ConfigureCamera(Camera camera,CreatorRenderSettings settings=null) {
        settings=settings??new CreatorRenderSettings();settings.Validate();
        camera.allowHDR=true;camera.allowMSAA=settings.MsaaSamples>1;
        var pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if(pipeline&&pipeline.msaaSampleCount!=settings.MsaaSamples)pipeline.msaaSampleCount=settings.MsaaSamples;
        var data=camera.GetUniversalAdditionalCameraData();data.renderPostProcessing=true;
        data.antialiasing=settings.UsesSmaa?AntialiasingMode.SubpixelMorphologicalAntiAliasing:settings.antialiasing==1?AntialiasingMode.FastApproximateAntialiasing:AntialiasingMode.None;data.antialiasingQuality=AntialiasingQuality.High;
        if(!camera.GetComponent<ActorEyeHighlightBinding>())camera.gameObject.AddComponent<ActorEyeHighlightBinding>();
        camera.GetComponent<ActorEyeHighlightBinding>().highlightColor=Color.white*settings.eyeHighlight;
    }
    public static void PrepareActor(GameObject actor) {
        foreach(var r in actor.GetComponentsInChildren<Renderer>(true)) {
            var mats=r.sharedMaterials.Where(m=>m).ToArray();
            // Rebuilt face decals/round eyes keep their ordinary URP pass.
            if(mats.Length>0&&mats.All(m=>m.shader&&m.shader.name=="Campus/Actor/Default"))r.gameObject.layer=30;
        }
    }
    public void ClearScene() {
        sceneFeature.SetActive(false);sceneFeature.ReleaseTargets();sceneFeature.researchDecals.Clear();
        sceneFeature.reflectionProbes=Array.Empty<ReflectionProbe>();sceneLight=null;
        UpdateBackground(is2D,false);
    }
    public void SetScene(Scene scene) {
        sceneFeature.SetActive(false);sceneFeature.ReleaseTargets();sceneFeature.researchDecals.Clear();
        var roots=scene.GetRootGameObjects();
        foreach(var v in roots.SelectMany(r=>r.GetComponentsInChildren<Volume>(true)))v.enabled=false;
        var lights=roots.SelectMany(r=>r.GetComponentsInChildren<Light>(true)).ToArray();
        sceneLight=lights.FirstOrDefault(l=>l.enabled&&l.gameObject.activeInHierarchy&&l.type==LightType.Directional);
        var supported=new[]{"Environment/Default","Environment/Vegetation","Environment/Emission","Environment/SimpleWater"};
        if(!sceneFeature.originalShader||!sceneFeature.aoShader)throw new Exception("场景渲染 Shader 不完整，请通过新版宿主启动并准备资源");
        foreach(var r in roots.SelectMany(r=>r.GetComponentsInChildren<Renderer>(true))) {
            var mats=r.sharedMaterials.Where(m=>m).ToArray();
            if(mats.Length>0&&mats.All(m=>m.renderQueue<=2500&&m.shader&&supported.Contains(m.shader.name)))r.gameObject.layer=31;
        }
        sceneFeature.nativeEnabled=true;sceneFeature.useGI=true;sceneFeature.setScreenToWorld=true;
        sceneFeature.indirectScale=.85f;sceneFeature.indirectTint=Vector3.one;
        sceneFeature.lightDirection=sceneLight?-sceneLight.transform.forward:Vector3.up;
        sceneFeature.directStrength=sceneLight?sceneLight.intensity:0;
        sceneFeature.directColor=sceneLight?(GraphicsSettings.lightsUseLinearIntensity?sceneLight.color.linear:sceneLight.color):Color.white;
        sceneFeature.shadowEnabled=sceneLight;sceneFeature.researchFixEmptyShadowFade=true;
        sceneFeature.aoEnabled=true;sceneFeature.aoUseOriginalChannel=true;sceneFeature.aoStrength=.5f;
        // Original projector masks remain the explicit candidate, never the old guessed shift.
        sceneFeature.researchDecalUseOriginalMask=true;sceneFeature.researchDecalsEnabled=true;
        sceneFeature.researchDecals.AddRange(roots.SelectMany(r=>r.GetComponentsInChildren<DecalProjector>(true)).Where(d=>d&&d.isActiveAndEnabled));
        sceneFeature.reflectionProbes=roots.SelectMany(r=>r.GetComponentsInChildren<ReflectionProbe>(true)).ToArray();
        sceneFeature.SetActive(true);Apply(settings);
    }
    public void Apply(CreatorRenderSettings value){
        value.Validate();settings=value;keyLightCachedSource=null;keyLightOrderedSegments=null;ConfigureCamera(camera,settings);
        sceneFeature.directStrength=(sceneLight?sceneLight.intensity:0)*settings.directLight;
        sceneFeature.indirectScale=settings.indirectLight;sceneFeature.emissionScale=settings.emission;
        SceneNativeLighting.SetLightmapScale(settings.indirectLight);
        sceneFeature.shadowEnabled=settings.shadows&&sceneLight;
        sceneFeature.aoEnabled=settings.ao;sceneFeature.aoStrength=settings.aoStrength;sceneFeature.aoRadius=settings.aoRadius;
        sceneFeature.researchDecalsEnabled=settings.decals;
        sceneFeature.ssrIntensity=settings.reflectionIntensity;sceneFeature.ssrSmoothness=settings.reflectionSmoothness;
        sceneFeature.ssrDistance=settings.ssrDistance;sceneFeature.ssrThickness=settings.ssrThickness;sceneFeature.ssrQuality=settings.ssrQuality;
        tone.mode.Override(settings.tonemapping==2?TonemappingMode.ACES:TonemappingMode.Neutral);
        bloom.intensity.Override(settings.bloomIntensity);bloom.threshold.Override(settings.bloomThreshold);colorAdjustments.postExposure.Override(settings.exposure);
        colorAdjustments.saturation.Override(settings.saturation);colorAdjustments.contrast.Override(settings.contrast);
        Shader.SetGlobalFloat("_SkinSaturation",settings.skinSaturation);
        UpdateBackground(is2D,sceneVisible);
    }
    void ApplyFallbackLight(){
        if(!fallbackLight)return;
        if(settings.mainLightOverride){
            fallbackLight.intensity=settings.mainLightIntensity;
            fallbackLight.color=settings.mainLightColor!=null&&settings.mainLightColor.Length==3?new Color(settings.mainLightColor[0],settings.mainLightColor[1],settings.mainLightColor[2],1f):defaultFallbackColor;
            if(settings.mainLightRotation!=null&&settings.mainLightRotation.Length==4)fallbackLight.transform.rotation=new Quaternion(settings.mainLightRotation[0],settings.mainLightRotation[1],settings.mainLightRotation[2],settings.mainLightRotation[3]);
            else if(settings.mainLightRotation!=null&&settings.mainLightRotation.Length==3)fallbackLight.transform.rotation=Quaternion.Euler(settings.mainLightRotation[0],settings.mainLightRotation[1],settings.mainLightRotation[2]);
            else fallbackLight.transform.rotation=defaultFallbackRotation;
        }else{
            fallbackLight.intensity=defaultFallbackIntensity;
            fallbackLight.color=defaultFallbackColor;
            fallbackLight.transform.rotation=defaultFallbackRotation;
        }
        if(fallbackLight&&previewRotationOverride.HasValue)fallbackLight.transform.rotation=previewRotationOverride.Value;
    }
    public void UpdateBackground(bool fixedImage,bool visible,bool? separate2D=null) {
        is2D=fixedImage;sceneVisible=visible;
        if(separate2D.HasValue)separate2DBackground=separate2D.Value;
        bool postActive=!is2D||separate2DBackground;
        // A display-ready 2D illustration must not be tone-mapped a second time unless separated from the camera pass.
        tone.active=postActive&&settings.tonemapping!=0;bloom.active=postActive&&settings.bloom;colorAdjustments.active=postActive;
        colorAdjustments.postExposure.Override(settings.exposure);
        sceneFeature.reflectionsEnabled=settings.reflections&&!is2D&&visible;sceneFeature.probesEnabled=settings.reflectionProbes;sceneFeature.ssrEnabled=settings.ssr;
        ApplyFallbackLight();
        if(fallbackLight)fallbackLight.enabled=!previewOff&&(!sceneLight||is2D||!visible);
        camera.clearFlags=!is2D&&visible&&sceneLight?CameraClearFlags.Skybox:CameraClearFlags.SolidColor;
        SyncKeyLight();
    }
    // The actor is lit by a matcap direction, not by a scene light, and it always turns to face the
    // camera. A world-fixed direction therefore changes the shading whenever the rig rotates; following
    // the camera keeps the angle between actor and key constant for the whole film.
    double keyLightTime;
    CreatorKeyLight keyLightCachedSource;
    CreatorKeyLightSegment[] keyLightOrderedSegments;
    public void SetKeyLightTime(double time){
        keyLightTime=double.IsNaN(time)||double.IsInfinity(time)||time<0?0:time;
    }
    public static CreatorKeyLightSegment[] SortKeyLightSegments(CreatorKeyLightSegment[] raw){
        if(raw==null||raw.Length==0)return null;
        return raw.Select((seg,index)=>(seg,index))
            .OrderBy(item=>item.seg.from)
            .ThenBy(item=>item.index)
            .Select(item=>item.seg)
            .ToArray();
    }
    void RefreshKeyLightBase(){
        if(!keyLightBaseReady){
            var g=Shader.GetGlobalVector("_MatCapMainLight");
            if(g.x!=0||g.y!=0||g.z!=0)keyLightBase=new Vector3(g.x,g.y,g.z);
            keyLightBaseReady=true;
        }
        var kl=settings?.keyLight;
        if(!ReferenceEquals(kl,keyLightCachedSource)){
            keyLightCachedSource=kl;
            keyLightOrderedSegments=SortKeyLightSegments(kl?.segments);
        }
    }
    static Vector3 TransformKeyLight(Vector3 dir,bool follow,Transform cameraTransform){
        return follow&&cameraTransform?cameraTransform.rotation*dir:dir;
    }
    public static Vector3 EvaluateKeyLight(CreatorRenderSettings settings,Vector3 defaultDirection,Transform cameraTransform,double time,CreatorKeyLightSegment[] orderedSegments=null){
        var kl=settings?.keyLight;
        Vector3 lastDir=kl?.direction!=null&&kl.direction.Length==3
            ?new Vector3(kl.direction[0],kl.direction[1],kl.direction[2])
            :defaultDirection;
        bool lastFollow=kl!=null&&kl.followCamera;
        Vector3 current=TransformKeyLight(lastDir,lastFollow,cameraTransform);
        var segments=orderedSegments??SortKeyLightSegments(kl?.segments);
        if(segments==null||segments.Length==0)return current;
        for(int i=0;i<segments.Length;i++){
            var seg=segments[i];
            if(time<seg.from)break;
            Vector3 nextDir=seg.direction!=null&&seg.direction.Length==3
                ?new Vector3(seg.direction[0],seg.direction[1],seg.direction[2])
                :lastDir;
            bool nextFollow=seg.followCamera;
            Vector3 target=TransformKeyLight(nextDir,nextFollow,cameraTransform);
            if(seg.transition>0f&&time<seg.from+seg.transition){
                float u=Mathf.SmoothStep(0f,1f,(float)((time-seg.from)/seg.transition));
                current=current.sqrMagnitude>1e-8f&&target.sqrMagnitude>1e-8f
                    ?Vector3.Slerp(current.normalized,target.normalized,u)*Mathf.Lerp(current.magnitude,target.magnitude,u)
                    :Vector3.Lerp(current,target,u);
            }else{
                current=target;
            }
            lastDir=nextDir;
            lastFollow=nextFollow;
        }
        return current;
    }
    public Vector3 ResolveKeyLight(double time){
        RefreshKeyLightBase();
        return EvaluateKeyLight(settings,keyLightBase,camera?camera.transform:null,time,keyLightOrderedSegments);
    }
    public void SyncKeyLight()=>SyncKeyLight(keyLightTime);
    public static float EvaluateKeyLightIntensity(CreatorRenderSettings settings,double time,CreatorKeyLightSegment[] orderedSegments=null){
        var kl=settings?.keyLight;
        float last=kl!=null&&kl.intensity>0?kl.intensity:1f,current=last;
        var segments=orderedSegments??SortKeyLightSegments(kl?.segments);
        if(segments==null)return current;
        foreach(var seg in segments){
            if(time<seg.from)break;
            float target=seg.intensity>0?seg.intensity:last;
            current=seg.transition>0f&&time<seg.from+seg.transition
                ?Mathf.Lerp(current,target,Mathf.SmoothStep(0f,1f,(float)((time-seg.from)/seg.transition)))
                :target;
            last=target;
        }
        return current;
    }
    public void SyncKeyLight(double time){
        SetKeyLightTime(time);
        var v=ResolveKeyLight(keyLightTime);
        Shader.SetGlobalVector("_MatCapMainLight",new Vector4(v.x,v.y,v.z,1));
        var k=EvaluateKeyLightIntensity(settings,keyLightTime,keyLightOrderedSegments);
        Shader.SetGlobalColor("_MatCapLightColor",new Color(keyLightColorBase.r*k,keyLightColorBase.g*k,keyLightColorBase.b*k,keyLightColorBase.a));
    }
    public static Texture2D ReadDisplay(RenderTexture rt, bool gpuColor=false) {
        var old=RenderTexture.active;
        if(gpuColor) {
            RenderTexture converted=null;Texture2D image=null;var oldSrgb=GL.sRGBWrite;
            try {
                // GPU hardware sRGB encoding into an 8-bit target; keep the PNG
                // exit unchanged so this path can be compared independently.
                converted=RenderTexture.GetTemporary(rt.width,rt.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                converted.filterMode=FilterMode.Point;
                using(CreatorExportProfiler.Measure("gpuConvertMs")){GL.sRGBWrite=true;Graphics.Blit(rt,converted);}
                RenderTexture.active=converted;
                image=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false,true);
                using(CreatorExportProfiler.Measure("readPixels8Ms"))image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                using(CreatorExportProfiler.Measure("apply8Ms"))image.Apply();
                return image;
            }finally{GL.sRGBWrite=oldSrgb;RenderTexture.active=old;if(converted)RenderTexture.ReleaseTemporary(converted);}
        }
        Texture2D linear=null;
        try {
            RenderTexture.active=rt;using(CreatorExportProfiler.Measure("floatTextureMs"))linear=new Texture2D(rt.width,rt.height,TextureFormat.RGBAFloat,false,true);
            using(CreatorExportProfiler.Measure("readPixelsMs"))linear.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);using(CreatorExportProfiler.Measure("floatApplyMs"))linear.Apply();
            Color[] pixels;using(CreatorExportProfiler.Measure("getPixelsMs"))pixels=linear.GetPixels();
            using(CreatorExportProfiler.Measure("gammaMs")){for(int i=0;i<pixels.Length;i++){var p=pixels[i];pixels[i]=new Color(Mathf.LinearToGammaSpace(p.r),Mathf.LinearToGammaSpace(p.g),Mathf.LinearToGammaSpace(p.b),p.a);}}
            Texture2D result;using(CreatorExportProfiler.Measure("rgbTextureMs")){result=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);result.SetPixels(pixels);}using(CreatorExportProfiler.Measure("rgbApplyMs"))result.Apply();return result;
        }finally{RenderTexture.active=old;if(linear)UnityEngine.Object.Destroy(linear);}
    }
    public void Dispose(){RenderPipelineManager.beginCameraRendering-=RenderHairShadows;sceneFeature.SetActive(false);sceneFeature.ReleaseTargets();if(volume)UnityEngine.Object.Destroy(volume.gameObject);if(profile)UnityEngine.Object.Destroy(profile);}
}
