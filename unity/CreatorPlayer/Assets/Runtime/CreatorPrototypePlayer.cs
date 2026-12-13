using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

// Research prototype: loads prepared local characters, without bundling game assets.
public class CreatorPrototypePlayer : MonoBehaviour {
 public Shader uiGraphShader; CreatorUIGraph uiGraph;
 [Serializable] class CachedScene {public string sceneId,source;public string[] files;}
 [Serializable] class CachedScenes {public CachedScene[] entries;}
 CachedScenes cachedScenes;string cachedBundleRoot;HashSet<string> loadedSceneFiles=new HashSet<string>{"shader","actor-shader","m_fdc"};
 void EnsureCachedScene(string id){
  if(scenePaths.ContainsKey(id))return;var item=cachedScenes?.entries?.FirstOrDefault(x=>x.sceneId==id);if(item==null)throw new Exception("Scene not available: "+id);
  AssetBundle sceneBundle=null;
  foreach(var name in item.files){if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"^[A-Za-z0-9_-]+$"))throw new Exception("Invalid scene dependency");if(loadedSceneFiles.Contains(name))continue;var file=Path.Combine(cachedBundleRoot,name+".bundle");var b=AssetBundle.LoadFromFile(file);if(!b)throw new Exception("Scene dependency unavailable: "+name);bundles.Add(b);loadedSceneFiles.Add(name);if(name==item.source)sceneBundle=b;}
  if(!sceneBundle)throw new Exception("Scene bundle unavailable: "+id);var paths=sceneBundle.GetAllScenePaths();if(paths.Length!=1)throw new Exception("Ambiguous scene paths: "+id);scenePaths[id]=paths[0];
 }
 string backgroundRoot; GameObject backgroundPlane; Texture2D backgroundTexture; string backgroundId="",backgroundImageFile; bool suppressBackgroundPlane;
 bool Separate2DBackground=>storyEffects!=null&&!string.IsNullOrEmpty(backgroundId)&&arrangementSceneVisible&&cameraObject!=null&&cameraObject.cullingMask!=0;
 void SetBackground(string id,string imageFile=null) {
  if(id==backgroundId&&imageFile==backgroundImageFile)return;
  if(string.IsNullOrEmpty(id)){backgroundId="";backgroundImageFile=null;if(backgroundPlane){backgroundPlane.SetActive(false);backgroundPlane.GetComponent<Renderer>().sharedMaterial.mainTexture=null;}if(backgroundTexture)Destroy(backgroundTexture);backgroundTexture=null;ApplySceneVisibility();return;}
  string path;
  if(id.StartsWith("2d-image-")){
   if(!Guid.TryParseExact(id.Substring(9),"D",out var assetId))throw new Exception("Invalid image scene ID");
   path=screenMedia.BackgroundPath(imageFile,assetId);
  }else{
   if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"^2d-env_2d_[A-Za-z0-9_-]+$"))throw new Exception("Invalid background ID");
   path=Path.Combine(backgroundRoot??"",id.Substring(3)+".png");if(string.IsNullOrEmpty(backgroundRoot)||!File.Exists(path))throw new Exception("2D background missing: "+id);
  }
  var tex=new Texture2D(2,2);if(!tex.LoadImage(File.ReadAllBytes(path))){Destroy(tex);throw new Exception("Invalid background image");}
  if(!backgroundPlane){backgroundPlane=GameObject.CreatePrimitive(PrimitiveType.Quad);Destroy(backgroundPlane.GetComponent<Collider>());backgroundPlane.name="CreatorFixedBackground";backgroundPlane.transform.SetParent(cameraObject.transform,false);backgroundPlane.GetComponent<Renderer>().sharedMaterial=new Material(fallbackShader);}
  if(backgroundTexture)Destroy(backgroundTexture);backgroundTexture=tex;backgroundPlane.GetComponent<Renderer>().sharedMaterial.mainTexture=tex;backgroundId=id;backgroundImageFile=imageFile;ApplySceneVisibility();FitBackground();
 }
 void FitBackground(){if(!backgroundPlane||string.IsNullOrEmpty(backgroundId))return;backgroundPlane.SetActive(arrangementSceneVisible&&!suppressBackgroundPlane);if(suppressBackgroundPlane)return;float d=cameraObject.farClipPlane*.9f;float h=2*d*Mathf.Tan(cameraObject.fieldOfView*Mathf.Deg2Rad*.5f),w=h*cameraObject.aspect,a=(float)backgroundTexture.width/backgroundTexture.height;if(w/h>a)h=w/a;else w=h*a;backgroundPlane.transform.localPosition=new Vector3(0,0,d);backgroundPlane.transform.localRotation=Quaternion.identity;backgroundPlane.transform.localScale=new Vector3(w,h,1);}
 // Key light direction for the actor skin. This is the only global that actually moves skin
 // shading; CREATOR_MATCAP_LIGHT lets a capture run sweep candidates without a recompile.
 static Vector4 SkinKeyLight(){
  var raw=Environment.GetEnvironmentVariable("CREATOR_MATCAP_LIGHT");
  if(!string.IsNullOrEmpty(raw)){
   var p=raw.Split(',');
   var inv=System.Globalization.CultureInfo.InvariantCulture;
   if(p.Length==3
    &&float.TryParse(p[0],System.Globalization.NumberStyles.Float,inv,out var x)
    &&float.TryParse(p[1],System.Globalization.NumberStyles.Float,inv,out var y)
    &&float.TryParse(p[2],System.Globalization.NumberStyles.Float,inv,out var z))
    return new Vector4(x,y,z,1);
  }
  return new Vector4(.2f,.8f,.5f,1);
 }
 // Overall brightness of the skin key light. Direction barely moves the face; this is what sets
 // its luma. CREATOR_MATCAP_COLOR sweeps candidates without a recompile.
 static Color SkinLightColor(){
  var raw=Environment.GetEnvironmentVariable("CREATOR_MATCAP_COLOR");
  if(!string.IsNullOrEmpty(raw)){
   var inv=System.Globalization.CultureInfo.InvariantCulture;
   var p=raw.Split(',');
   if(p.Length==1&&float.TryParse(p[0],System.Globalization.NumberStyles.Float,inv,out var g))return new Color(g,g,g,1);
   if(p.Length==3
    &&float.TryParse(p[0],System.Globalization.NumberStyles.Float,inv,out var r)
    &&float.TryParse(p[1],System.Globalization.NumberStyles.Float,inv,out var gg)
    &&float.TryParse(p[2],System.Globalization.NumberStyles.Float,inv,out var b))return new Color(r,gg,b,1);
  }
  return Color.white;
 }
 void LateUpdate(){FitBackground();linearRendering?.SyncKeyLight();if(lightProbe&&Time.frameCount%30==0)DumpLighting("tick");}
 // Diagnostic only (-creator-light-probe): the actor is shaded from Shader globals that nothing
 // in this project refreshes per scene, so print every candidate that could move them.
 void DumpLighting(string tag){
  if(!lightProbe)return;
  try{
   System.Func<string,string> g=n=>{var v=Shader.GetGlobalVector(n);return string.Format(System.Globalization.CultureInfo.InvariantCulture,"({0:F3},{1:F3},{2:F3},{3:F3})",v.x,v.y,v.z,v.w);};
   var line=string.Format(System.Globalization.CultureInfo.InvariantCulture,
    "{0} frame={1} rt={2:F2} scene={3} bg={4} matcap={5} lightDir={6} mainPos={7} mainCol={8} ambMode={9} ambSky={10} ambEq={11} ambGr={12} ambInt={13:F2} sun={14} globalShadowKw={15} | {16}",
    tag,Time.frameCount,Time.realtimeSinceStartup,currentSceneId,backgroundId,
    g("_MatCapMainLight"),g("_LightDirection"),g("_MainLightPosition"),g("_MainLightColor"),
    RenderSettings.ambientMode,RenderSettings.ambientSkyColor,RenderSettings.ambientEquatorColor,RenderSettings.ambientGroundColor,
    RenderSettings.ambientIntensity,RenderSettings.sun?RenderSettings.sun.name:"-",
    Shader.IsKeywordEnabled("_ACTOR_SHADOWS")?1:0,linearRendering!=null?linearRendering.Diagnostics:"-");
   File.AppendAllText(Path.Combine(output,"lighting-probe.txt"),line+"\n");
   var lsb=new System.Text.StringBuilder("lights:");
   foreach(var l in UnityEngine.Object.FindObjectsOfType<Light>()){var fw=l.transform.forward;lsb.Append(' ').Append(l.name).Append('|').Append(l.type).Append('|').Append(l.enabled?1:0).Append('|').Append(l.intensity.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)).Append("|fwd=(").Append(fw.x.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(fw.y.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(fw.z.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)).Append(')');}
   File.AppendAllText(Path.Combine(output,"lighting-probe.txt"),lsb.ToString()+"\n");
  }catch(Exception e){try{File.AppendAllText(Path.Combine(output,"lighting-probe.txt"),"dump-failed "+tag+" "+e.Message+"\n");}catch{}}
 }
 [Serializable] class ActorState { public CreatorGazeLayer[] gaze; public CreatorMotionLayer[] motionLayers; public string id, motionId, characterId, idleMotionId, costumeId, blendMotionId, placementId; public float[] position, rotation, scale; public bool visible, motionActive, motionLoop, blendActive; public float motionTime, idleMotionTime, faceWeight, blendMotionTime, blendWeight; public FaceWeight[] faceShapes; }
 [Serializable] class SceneProp { public string id; public float[] position,rotation,scale; public bool visible; }
 [Serializable] class CostumeEntry { public string id,name,character; public string[] dependencies; }
 [Serializable] class CostumeCatalog { public CostumeEntry[] costumes; }
 [Serializable] class FaceWeight { public string name; public float weight,time; }
 [Serializable] class FaceShape { public string name; public int[] indices; public float[] offsets; }
 [Serializable] class FilmMotion { public bool isAdditive; public string id, file, clip; }
 [Serializable] class FilmMotionCatalog { public FilmMotion[] motions; }
 [Serializable] class FaceData { public string source; public int vertexCount; public FaceShape[] shapes; }
 [Serializable] class DecalDefinition { public string name; public Vector2 uvScale,uvBias; public Vector3 pivot,size; public int scaleMode,layerMask; }
 [Serializable] class DecalData { public string source; public DecalDefinition[] projectors; }
 [Serializable] class FaceBoneMatrix { public float[] values; }
 [Serializable] class FaceBoneWeight { public int vertex,bone; public float weight; }
 [Serializable] class FaceBoneData { public string source; public int vertexCount; public string[] bones; public FaceBoneMatrix[] bindposes; public FaceBoneWeight[] eyeWeights; }
 [Serializable] class EyeMaterialData { public string code,effect; public int tileX,tileY,fps; }
 class EyeMaterialResource { public EyeMaterialData data; public Texture2D[] textures; }
 class FaceInstance { public CreatorGazePose gaze; public FringeFaceContact fringe; public Mesh mesh, decalMesh; public Vector3[] original; public string last=null; public GameObject[] roundEyes; public FaceBoneData boneData; public Matrix4x4[] eyeBinds; public MeshRenderer faceRenderer; public int eyeMaterialIndex=-1; public Material originalEye,eyeMaterial; public Dictionary<string,CreatorFaceDecal> decals=new Dictionary<string,CreatorFaceDecal>(); public Dictionary<string,GameObject> headEffects=new Dictionary<string,GameObject>(); }
 [Serializable] class Command { public CreatorSubtitleRun[] subtitleRuns; public string sceneImageFile; public float[] editorGazePoint; public string editorGazeActor; public bool editorPickPoint; public string readShot,writeShot,layoutNodeId; public bool previewCapture; public CreatorMaskEdit maskEdit; public string physicsMode,actorPlacementId; public int physicsFrame,physicsFrameRate; public Command[] queueFrames; public int queueCapacity; public string queueSession; public bool profileExport; public bool skipPreRender,gpuColor,gpuVideo; public int frameIndex,exportIndex,gpuVideoFps; public string runId; public CreatorCompositionState composition;
 readonly Dictionary<string,Texture2D> codeImages=new Dictionary<string,Texture2D>();
 readonly Dictionary<string,string> codeImageKeys=new Dictionary<string,string>();
 void SetCodeImages(CreatorCompositionState state){var live=new HashSet<string>();foreach(var n in state?.nodes??Array.Empty<CreatorCompositionNode>()){if(n.kind!="codeUI")continue;live.Add(n.id);if(codeImageKeys.TryGetValue(n.id,out var key)&&key==n.png)continue;var bytes=Convert.FromBase64String(n.png);if(bytes.Length<24||bytes[0]!=137||bytes[1]!=80||bytes[2]!=78||bytes[3]!=71)throw new Exception("Invalid UI PNG");long width=((long)bytes[16]<<24)|((long)bytes[17]<<16)|((long)bytes[18]<<8)|bytes[19],height=((long)bytes[20]<<24)|((long)bytes[21]<<16)|((long)bytes[22]<<8)|bytes[23];if(width<1||height<1||width>1920||height>1920)throw new Exception("UI PNG size exceeded");var image=new Texture2D(2,2,TextureFormat.RGBA32,false,false);if(!image.LoadImage(bytes)){Destroy(image);throw new Exception("Invalid UI PNG");}image.wrapMode=TextureWrapMode.Clamp;if(codeImages.TryGetValue(n.id,out var old))Destroy(old);codeImages[n.id]=image;codeImageKeys[n.id]=n.png;}foreach(var id in codeImages.Keys.Where(id=>!live.Contains(id)).ToArray()){Destroy(codeImages[id]);codeImages.Remove(id);codeImageKeys.Remove(id);}} public CreatorEffectState postEffects; public CreatorMediaDraw[] mediaDraws;public string mediaSelectedId;public bool mediaEditable,mediaSnap; public CreatorRenderSettings renderSettings; public CreatorUIDraw[] uiDraws; public bool captureUiLayer; public CreatorUIRect[] uiRects; public bool includeUiOverlay; public CreatorMotionLayer[] motionLayers; public string token, kind, thumbnailTarget, sceneId, subtitleText, subtitleSpeaker, subtitleStyle, subtitleFont, subtitleColor, subtitleColorEnd, subtitleNameTextColor, motionId, idleMotionId, blendMotionId, editorSelectedId, editorSelectedKind, editorPropId, gizmoTestPhase, editorToolMode; public ActorState[] actorInstances; public SceneProp[] sceneProps; public int id, frameWidth, frameHeight, frameSupersampling, gizmoTestAxis; public float[] actorPosition, actorRotation, actorScale, editorSelectedScale, cameraPosition, cameraRotation; public float fov; public float motionTime, idleMotionTime, outlineWidth, blendMotionTime, blendWeight, gizmoTestDelta; public bool motionActive, motionLoop, physicsEnabled, hasOutlineSettings, hasArrangement, sceneVisible, cameraEnabled, blendActive, editorCanMove, includeEditorGizmo; }
 [Serializable] class PhysicsMetric { public FringeFaceContact.RotationSample[] fringeRotations; public string physicsMode; public bool skirtProjectionRan; public string actor,surfaceDescription; public int quartzDrivers,skirtDrivers,hairDrivers,chainLinks; public float skirtDriverAngle,hairDriverAngle; public int overlaps,pairs,headPairs,torsoPairs,headOverlaps,torsoOverlaps,fringeSamples,fringeBefore,fringeAfter,surfaceSamples,surfaceBefore,surfaceAfter,triangleSamples,triangleBefore,triangleAfter,lowerTriangleBefore,lowerTriangleAfter; public float maxDepth,totalDepth,headDepth,torsoDepth,fringeDepthBefore,fringeDepthAfter,surfaceDepthBefore,surfaceDepthAfter,triangleDepthBefore,triangleDepthAfter; }
 [Serializable] class Reply { public CreatorMaskDrag maskEvent; public string queueSession; public bool queueAdmitted; public int queueEnqueued,queueSubmitted,queueReported,queuePendingBytes,queueHighWater,queueByteHighWater,queueFullCount; public double queueIdleMs; public Reply[] queueResults; public int gpuAccepted,gpuCompleted; public int exportTargetFrameRate,exportVSyncCount; public string gpuOutput; public CreatorExportTiming exportTiming; public CreatorScreenMedia.EditEvent mediaEvent; public bool sceneReady; public string sceneId; public int id; public bool ok; public string error; public PhysicsMetric[] physicsMetrics; public CreatorSceneGizmo.EditEvent gizmoEvent; public string gizmoToolMode; }
 class Work { public long queued,started; public CreatorExportTiming timing; public Command command; public string result; public ManualResetEventSlim done = new ManualResetEventSlim(); }
 CreatorCompositionState composition;
 CreatorShotFrames shotFrames;string previewShot;bool shotWorker;bool lightProbe;bool previewOff;Quaternion? previewRotationOverride;
 readonly CreatorMaskHandles maskHandles=new CreatorMaskHandles();
 float[] LayerQuad(string id)=>mediaQuads?.FirstOrDefault(d=>d.id==id)?.points;
 CreatorMediaDraw[] mediaQuads;
 readonly Dictionary<string,Texture2D> codeImages=new Dictionary<string,Texture2D>();
 readonly Dictionary<string,string> codeImageKeys=new Dictionary<string,string>();
 void SetCodeImages(CreatorCompositionState state){var live=new HashSet<string>();foreach(var n in state?.nodes??Array.Empty<CreatorCompositionNode>()){if(n.kind!="codeUI")continue;live.Add(n.id);if(codeImageKeys.TryGetValue(n.id,out var key)&&key==n.png)continue;var bytes=Convert.FromBase64String(n.png);if(bytes.Length<24||bytes[0]!=137||bytes[1]!=80||bytes[2]!=78||bytes[3]!=71)throw new Exception("Invalid UI PNG");long width=((long)bytes[16]<<24)|((long)bytes[17]<<16)|((long)bytes[18]<<8)|bytes[19],height=((long)bytes[20]<<24)|((long)bytes[21]<<16)|((long)bytes[22]<<8)|bytes[23];if(width<1||height<1||width>1920||height>1920)throw new Exception("UI PNG size exceeded");var image=new Texture2D(2,2,TextureFormat.RGBA32,false,false);if(!image.LoadImage(bytes)){Destroy(image);throw new Exception("Invalid UI PNG");}image.wrapMode=TextureWrapMode.Clamp;if(codeImages.TryGetValue(n.id,out var old))Destroy(old);codeImages[n.id]=image;codeImageKeys[n.id]=n.png;}foreach(var id in codeImages.Keys.Where(id=>!live.Contains(id)).ToArray()){Destroy(codeImages[id]);codeImages.Remove(id);codeImageKeys.Remove(id);}}
 CreatorGpuVideoExport gpuVideoExport;bool gpuExportBusy;
 CreatorExportQueue<Work> exportQueue;
 CreatorExportQueue<Work>.Item exportQueueActive;
 string exportQueueSession,exportQueueError;
 bool exportQueueClosing;
 double exportQueueIdleMs;long exportQueueIdleStart;

 string storyError;public Shader postEffectShader;CreatorPostEffects storyEffects;int exportWorldScale=1;CreatorDialogueLayer storyDialogue;
 public Shader selectionShellShader, gizmoAxisShader; CreatorSceneGizmo editorGizmo;CreatorScreenMedia screenMedia;
 public Shader fallbackShader;
 public Shader faceDecalShader;
 public Shader roundEyeShader;
 public UniversalRenderPipelineAsset actorPipeline;
 public ActorOutlineFeature actorOutline;
 public CreatorSceneLightingFeature sceneLighting; CreatorLinearRendering linearRendering; Light previewLight;
 readonly ConcurrentQueue<Work> pending = new ConcurrentQueue<Work>();
 readonly List<AssetBundle> bundles = new List<AssetBundle>();
 readonly Dictionary<string,AssetBundle> namedBundles = new Dictionary<string,AssetBundle>();
 readonly Dictionary<string,EyeMaterialResource> eyeMaterialResources = new Dictionary<string,EyeMaterialResource>();
 class CharacterResources { public AssetBundle body,hair,face; public Vector3[] original; public int vertexCount; public Dictionary<string,FaceShape> shapes=new Dictionary<string,FaceShape>(); }
 readonly Dictionary<string,CharacterResources> roster = new Dictionary<string,CharacterResources>();
 readonly HashSet<string> rosterCodes = new HashSet<string>(); string bundleRoot, rosterFaceDir, decalDataDir, roundEyesDir, faceBoneDir, headEffectDir, eyeMaterialDir; Material mainOriginalEye;
 static readonly HashSet<string> allowedCharacters = new HashSet<string>("hski fktn amao kllj kcna ssmk shro hrnm hume jsna hmsz atbm nasr krnh hkne trda trvi trvo".Split(' '));
 readonly Dictionary<string,GameObject> copies = new Dictionary<string,GameObject>();
 readonly Dictionary<string,Vector3> copyBaseScales = new Dictionary<string,Vector3>(); Vector3 mainBaseScale=Vector3.one;
 readonly Dictionary<string,string> copyCharacters = new Dictionary<string,string>();
 readonly Dictionary<string,string> copyCostumes = new Dictionary<string,string>();
 readonly Dictionary<string,CostumeEntry> costumes = new Dictionary<string,CostumeEntry>(); string costumeRoot;
 readonly Dictionary<string,Avatar> copyAvatars = new Dictionary<string,Avatar>();
 readonly Dictionary<string,PlayableGraph> copyGraphs = new Dictionary<string,PlayableGraph>();
 readonly Dictionary<string,Dictionary<string,AnimationClipPlayable>> copyMotions = new Dictionary<string,Dictionary<string,AnimationClipPlayable>>();
 readonly Dictionary<string,AnimationPlayableOutput> copyOutputs = new Dictionary<string,AnimationPlayableOutput>();
 readonly Dictionary<string,AnimationMixerPlayable> copyMixers = new Dictionary<string,AnimationMixerPlayable>();
 readonly Dictionary<string,CreatorAnimationLayers> copyLayers=new Dictionary<string,CreatorAnimationLayers>(); CreatorAnimationLayers mainLayers;
 AnimationMixerPlayable mainMixer; string mainBlendId=""; float mainBlendTime,mainBlendWeight; bool mainBlendActive;
 class CopyPhysics { public ActorClothPhysics[] solvers; public readonly ActorPhysicsPlayback playback=new ActorPhysicsPlayback(); }
 readonly Dictionary<string,CopyPhysics> copyPhysics = new Dictionary<string,CopyPhysics>();
 string quartzDir,swingDir,hairSwingDir,faceSwingDir; ActorClothPhysics mainHairCloth; float testSkirtAngle=-1f;
 const string QuietIdle="mot_photo_chr_cmmn_stand-idle-001_lp_b";
 readonly Dictionary<string,AnimationClip> motionClips = new Dictionary<string,AnimationClip>();
 readonly Dictionary<string,FilmMotion> filmMotions = new Dictionary<string,FilmMotion>();
 readonly Dictionary<string,AssetBundle> filmMotionBundles = new Dictionary<string,AssetBundle>();
 readonly Dictionary<string,AnimationClipPlayable> mainMotions = new Dictionary<string,AnimationClipPlayable>();
 AnimationPlayableOutput mainOutput; string selectedMotion="shy";
 readonly Dictionary<string,FaceInstance> faceInstances = new Dictionary<string,FaceInstance>(); FaceShape mouthShape; readonly Dictionary<string,FaceShape> faceShapes = new Dictionary<string,FaceShape>(); int faceVertexCount; Vector3[] faceOriginal;
 readonly Dictionary<Renderer,bool> sceneOriginalVisibility = new Dictionary<Renderer,bool>();
 class ChairState { public Transform transform; public Vector3 position,scale; public Quaternion rotation; }
 readonly Dictionary<string,ChairState> classroomChairs=new Dictionary<string,ChairState>(); SceneProp[] requestedSceneProps=Array.Empty<SceneProp>();
 bool arrangementSceneVisible=true; string subtitleText="", subtitleSpeaker="", subtitleStyle="box", subtitleColor="#57576D", subtitleColorEnd="#57576D", subtitleNameTextColor="#ffffff"; Texture2D coloredName; string coloredNameKey=""; CreatorSubtitleRun[] subtitleRuns;string subtitleFontId; readonly CreatorSubtitleFonts guiFonts=new CreatorSubtitleFonts();
 Texture2D dialogueBackground,dialogueFrame,dialogueName;
 readonly Dictionary<string,string> scenePaths = new Dictionary<string,string>();
 CreatorUIRect[] uiRects=Array.Empty<CreatorUIRect>(); string lastStateSceneId; string currentSceneId, requestedSceneId, sceneError; bool sceneBusy;
 GameObject body; Camera cameraObject; PlayableGraph graph; AnimationClipPlayable motion; AnimationClip clip; ActorClothPhysics cloth; readonly ActorPhysicsPlayback mainPlayback=new ActorPhysicsPlayback(); ActorClothPhysics[] mainSolvers=Array.Empty<ActorClothPhysics>(); TcpListener listener; Thread thread; volatile bool running; string token, output; bool connectToHost; int sessionPort;
 string OptionalArg(string name) { var args=Environment.GetCommandLineArgs(); int i=Array.IndexOf(args,name); return i>=0 && i+1<args.Length ? args[i+1] : null; }
 string Arg(string name) { var args=Environment.GetCommandLineArgs(); int i=Array.IndexOf(args,name); if(i<0||i+1>=args.Length) throw new Exception("Missing "+name); return args[i+1]; }
 AssetBundle Load(string root,string name) { if(namedBundles.TryGetValue(name,out var cached))return cached;var bundle=AssetBundle.LoadFromFile(name=="shader"&&!string.IsNullOrEmpty(OptionalArg("-creator-render-shaders"))?OptionalArg("-creator-render-shaders"):Path.Combine(root,name+".bundle")); if(!bundle) throw new Exception("Cannot load "+name); bundles.Add(bundle);namedBundles.Add(name,bundle); return bundle; }
 GameObject Instance(AssetBundle bundle) { foreach(var name in bundle.GetAllAssetNames()) { var prefab=bundle.LoadAsset<GameObject>(name); if(prefab) return Instantiate(prefab); } throw new Exception("Prefab missing"); }
 void Restore(SkinnedMeshRenderer skin) { var bones=skin.bones; var binds=skin.sharedMesh.bindposes; int Depth(Transform t) { int n=0; while(t&&t.parent) { n++; t=t.parent; } return n; } foreach(int i in Enumerable.Range(0,Math.Min(bones.Length,binds.Length)).Where(i=>bones[i]).OrderBy(i=>Depth(bones[i]))) { var b=bones[i]; var local=b.parent.worldToLocalMatrix*(skin.transform.localToWorldMatrix*binds[i].inverse); b.localPosition=local.GetColumn(3); b.localRotation=local.rotation; b.localScale=local.lossyScale; } }
 void Start() {
  try {
   output=Path.GetFullPath(Arg("-creator-output"));
   shotFrames=new CreatorShotFrames(OptionalArg("-creator-shot-root"));shotWorker=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-shot-worker")>=0;
   storyEffects=new CreatorPostEffects(postEffectShader);storyDialogue=new CreatorDialogueLayer(uiGraphShader);uiGraph=new CreatorUIGraph(uiGraphShader,OptionalArg("-creator-ui-data"));screenMedia=new CreatorScreenMedia(uiGraphShader,OptionalArg("-creator-media-root"),transform,OptionalArg("-creator-media-decoder"),output);
   string root=Path.GetFullPath(Arg("-creator-bundles"));bundleRoot=root; token=Arg("-creator-token");swingDir=OptionalArg("-creator-swing-dir");hairSwingDir=OptionalArg("-creator-hair-swing-dir");faceSwingDir=OptionalArg("-creator-face-swing-dir");quartzDir=OptionalArg("-creator-quartz-dir");
   if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)throw new Exception("当前原始资源渲染只支持 Direct3D 11，请通过新版创作器启动。实际图形后端："+SystemInfo.graphicsDeviceType);
   string dialogueDir=OptionalArg("-creator-dialogue-assets");if(!string.IsNullOrEmpty(dialogueDir)){dialogueBackground=LoadTexture(Path.Combine(dialogueDir,"message_bg.png"));dialogueFrame=LoadTexture(Path.Combine(dialogueDir,"frame_message_bg.png"));dialogueName=LoadTexture(Path.Combine(dialogueDir,"name_bg.png"));}
   // A/B probe only: keep normal sessions at 60; the hidden test process owns this override.
   bool uncappedProbe=Environment.GetEnvironmentVariable("CREATOR_TEST_INSTANCE")=="1"&&Environment.GetEnvironmentVariable("CREATOR_DIAGNOSTIC_UNCAPPED")=="1";
   lightProbe=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-light-probe")>=0;
   var plRot=OptionalArg("-creator-preview-light-rotate")??Environment.GetEnvironmentVariable("CREATOR_PREVIEW_ROT");
   if(!string.IsNullOrEmpty(plRot)){var p=plRot.Split(',');if(p.Length==3&&float.TryParse(p[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var rx)&&float.TryParse(p[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var ry)&&float.TryParse(p[2],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var rz))previewRotationOverride=Quaternion.Euler(rx,ry,rz);}
   previewOff=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-preview-light-off")>=0||Environment.GetEnvironmentVariable("CREATOR_PREVIEW_OFF")=="1";
   Application.runInBackground=true; Application.targetFrameRate=uncappedProbe?-1:60; QualitySettings.vSyncCount=0;
   if(actorPipeline) {
    GraphicsSettings.defaultRenderPipeline=actorPipeline; QualitySettings.renderPipeline=actorPipeline;
    RenderSettings.ambientMode=AmbientMode.Trilight; RenderSettings.ambientSkyColor=new Color(.8f,.787328f,.7208f,1f); RenderSettings.ambientEquatorColor=new Color(.8f,.79098f,.77647f,1f); RenderSettings.ambientGroundColor=new Color(.498f,.47697f,.45218f,1f); RenderSettings.ambientIntensity=1f;
    Shader.SetGlobalVector("_MatCapMainLight",SkinKeyLight()); Shader.SetGlobalVector("_MatCapRimLight",new Vector4(.1f,.8f,.5f,1));
    Shader.SetGlobalColor("_MatCapLightColor",SkinLightColor()); Shader.SetGlobalColor("_MatCapRimColor",new Color(.08f,.08f,.08f,1));
    Shader.SetGlobalFloat("_SkinSaturation",1); Shader.SetGlobalColor("_ShadeMultiplyColor",Color.white); Shader.SetGlobalColor("_ShadeAdditiveColor",Color.black); Shader.SetGlobalVector("_MatCapParam",new Vector4(0,0,1,0));
    var light=new GameObject("ExperimentalPreviewLight").AddComponent<Light>();previewLight=light; light.type=LightType.Directional; light.color=Color.white; light.transform.rotation=new Quaternion(.08526994f,-.8182329f,.41472894f,.38887528f); light.intensity=3f;
    if(Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-outline-off")>=0 && actorOutline) actorOutline.settings.width=0;
   }
   Load(root,"shader"); Load(root,"actor-shader"); Load(root,"m_fdc");
   var preload=OptionalArg("-creator-preload-costumes");if(!string.IsNullOrEmpty(preload)){var names=preload.Split(',');if(names.Length>32||names.Distinct().Count()!=names.Length||names.Any(n=>!ValidBodyName(n)))throw new Exception("Invalid preload dependencies");foreach(var name in names)Load(root,name);}
   decalDataDir=OptionalArg("-creator-face-decal-dir");roundEyesDir=OptionalArg("-creator-round-eye-dir");faceBoneDir=OptionalArg("-creator-face-bone-dir");headEffectDir=OptionalArg("-creator-head-effect-dir");eyeMaterialDir=OptionalArg("-creator-eye-material-dir");
   body=Instance(Load(root,"mdl_chr_ttmr-casl-0002_body")); mainBaseScale=body.transform.localScale; var skin=body.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(x=>x.name=="Geo_Body"); Restore(skin);
   var clothPath=OptionalArg("-creator-cloth");
   if(!string.IsNullOrEmpty(clothPath)) { var data=JsonUtility.FromJson<ActorClothPhysics.Data>(File.ReadAllText(clothPath)); if(data==null||data.source!="mdl_chr_ttmr-casl-0002_body") throw new Exception("Cloth metadata does not match outfit"); cloth=body.AddComponent<ActorClothPhysics>(); cloth.simulateInLateUpdate=false; cloth.maxAngle=20f;var angleOverride=OptionalArg("-creator-skirt-angle");if(angleOverride!=null){if(!float.TryParse(angleOverride,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var angle)||angle<0||angle>30)throw new Exception("Invalid test skirt angle");testSkirtAngle=angle;}cloth.refineContacts=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-refine-contacts")>=0;cloth.collisionRadiusScale=.8f;cloth.separateClothingLayers=true;cloth.layerSeparation=.02f;var authored=ReadQuartz(data.source);cloth.includeOtherDynamic=authored!=null;cloth.Configure(body.transform,data,authored,legacyGarmentsOnly:true);SetupSkirtSurface(cloth,skin); }
   var head=body.GetComponentsInChildren<Transform>(true).First(x=>x.name=="Head"); var hair=Instance(Load(root,"mdl_chr_ttmr-base-0000_hair")); hair.transform.SetParent(head,false);if(hairSwingDir!=null)mainHairCloth=AttachCopyPhysics(hair,"mdl_chr_ttmr-base-0000_hair",hairSwingDir);
   var fb=Load(root,"ttmr-face-exposed"); var face=Instance(fb); face.transform.SetParent(head,false); var fr=face.GetComponentInChildren<MeshRenderer>(true); var mesh=fb.LoadAsset<Mesh>("_CombinedFaceMesh"); if(!fr||!mesh) throw new Exception("Face mesh missing"); faceOriginal=mesh.vertices;
   var faceGo=new GameObject("face"); faceGo.transform.SetParent(body.transform,false); faceGo.AddComponent<MeshFilter>().sharedMesh=mesh; faceGo.AddComponent<MeshRenderer>().sharedMaterials=fr.sharedMaterials; mainOriginalEye=fr.sharedMaterials.FirstOrDefault(m=>m&&m.name=="m_eye");faceGo.transform.SetParent(head,true); fr.enabled=false;
   foreach(var renderer in body.GetComponentsInChildren<Renderer>(true)) if(renderer.enabled) {
    if(renderer is SkinnedMeshRenderer sm) sm.updateWhenOffscreen=true;
    if(actorPipeline) {
     foreach(var mat in renderer.sharedMaterials) if(mat) {
      if(!mat.shader || !mat.shader.isSupported) throw new Exception("Unsupported material shader: "+mat.name);
      
      
     }
    } else {
     var mats=new List<Material>(); foreach(var src in renderer.sharedMaterials) { if(!src) { mats.Add(null); continue; } var dst=new Material(fallbackShader); var props=src.GetTexturePropertyNames(); var p=new[]{"_BaseMap","_MainTex","_BaseColorMap","_ColorTex"}.FirstOrDefault(x=>props.Contains(x)&&src.GetTexture(x)); if(p!=null) dst.mainTexture=src.GetTexture(p); mats.Add(dst); } renderer.sharedMaterials=mats.ToArray();
    }
   }
   var facePath=OptionalArg("-creator-face-shapes");
   if(!string.IsNullOrEmpty(facePath)){var data=JsonUtility.FromJson<FaceData>(File.ReadAllText(facePath));faceVertexCount=data?.vertexCount??0;if(faceVertexCount!=mesh.vertexCount||data.shapes==null)throw new Exception("Invalid face shape metadata");foreach(var shape in data.shapes){if(shape==null||string.IsNullOrEmpty(shape.name)||shape.indices==null||shape.offsets==null||shape.offsets.Length!=shape.indices.Length*3||shape.indices.Any(i=>i<0||i>=faceVertexCount)||shape.offsets.Any(v=>float.IsNaN(v)||float.IsInfinity(v))||faceShapes.ContainsKey(shape.name))throw new Exception("Invalid face shape metadata");faceShapes.Add(shape.name,shape);}if(!faceShapes.TryGetValue("b_mouth.mouth_001",out mouthShape))throw new Exception("Mouth shape missing");}
   rosterFaceDir=OptionalArg("-creator-roster-face-dir");var codes=OptionalArg("-creator-roster-codes");
   if(!string.IsNullOrEmpty(rosterFaceDir)&&!string.IsNullOrEmpty(codes))foreach(var code in codes.Split(',')){if(!allowedCharacters.Contains(code))throw new Exception("Invalid character code");rosterCodes.Add(code);}
   var motionPath=OptionalArg("-creator-motion");
   if(!string.IsNullOrEmpty(motionPath)) {
    SetupMotion(motionPath);
    foreach(var name in new[]{"idle","angry","yes"}) { var extra=OptionalArg("-creator-motion-"+name); if(!string.IsNullOrEmpty(extra))LoadMotion(name,extra); }
   }
   var filmPath=OptionalArg("-creator-film-motions");
   if(!string.IsNullOrEmpty(filmPath)) { var catalog=JsonUtility.FromJson<FilmMotionCatalog>(File.ReadAllText(filmPath));if(catalog?.motions==null||catalog.motions.Length>5000)throw new Exception("Invalid motion catalog");foreach(var item in catalog.motions){if(item==null||string.IsNullOrEmpty(item.id)||!System.Text.RegularExpressions.Regex.IsMatch(item.id,"^film-[0-9a-f]{24}$")||string.IsNullOrEmpty(item.file)||!Path.IsPathRooted(item.file)||string.IsNullOrEmpty(item.clip)||item.clip.Length>180||filmMotions.ContainsKey(item.id))throw new Exception("Invalid motion catalog entry");filmMotions.Add(item.id,item);} }
   var costumePath=OptionalArg("-creator-costume-manifest");costumeRoot=OptionalArg("-creator-costume-root");
   if(!string.IsNullOrEmpty(costumePath)){if(string.IsNullOrEmpty(costumeRoot)||!Path.IsPathRooted(costumeRoot))throw new Exception("Invalid costume root");var catalog=JsonUtility.FromJson<CostumeCatalog>(File.ReadAllText(costumePath));if(catalog?.costumes==null||catalog.costumes.Length>5000)throw new Exception("Invalid costume catalog");foreach(var item in catalog.costumes){if(item==null||string.IsNullOrEmpty(item.id)||!System.Text.RegularExpressions.Regex.IsMatch(item.id,"^asset-costume-[0-9a-f]{24}$")||string.IsNullOrEmpty(item.character)||(item.character!="ttmr"&&!allowedCharacters.Contains(item.character))||string.IsNullOrEmpty(item.name)||!System.Text.RegularExpressions.Regex.IsMatch(item.name,"^mdl_chr_"+item.character+"-[a-z0-9]+-[a-z0-9]+_body$")||item.dependencies==null||item.dependencies.Length>32||item.dependencies.Any(n=>!ValidBodyName(n)||n==item.name)||item.dependencies.Distinct().Count()!=item.dependencies.Length||costumes.ContainsKey(item.id))throw new Exception("Invalid costume entry");costumes.Add(item.id,item);}}
   BindContacts(cloth,mainHairCloth,face,faceGo.GetComponent<MeshFilter>(),"ttmr");
   mainSolvers=new[]{cloth,mainHairCloth}.Where(s=>s).ToArray();
   CreatorLinearRendering.PrepareActor(body);
   ActorHairShadow.Bind(hair,faceGo.GetComponent<MeshRenderer>());
   cameraObject=new GameObject("Camera").AddComponent<Camera>(); cameraObject.clearFlags=CameraClearFlags.SolidColor; cameraObject.backgroundColor=Color.white; cameraObject.transform.position=new Vector3(0,1,3); cameraObject.transform.rotation=Quaternion.Euler(0,180,0); cameraObject.fieldOfView=35; if(!selectionShellShader||!gizmoAxisShader)throw new Exception("Editor gizmo shaders missing"); editorGizmo=gameObject.AddComponent<CreatorSceneGizmo>();editorGizmo.Configure(cameraObject,selectionShellShader,gizmoAxisShader);linearRendering=new CreatorLinearRendering(cameraObject,sceneLighting,previewLight,namedBundles["shader"]);linearRendering.previewOff=previewOff;linearRendering.previewRotationOverride=previewRotationOverride;
   File.WriteAllText(Path.Combine(output,"renderer.txt"),"mode="+(actorPipeline?"experimental-urp-original-shader":"unlit-fallback")+"\ncolorSpace="+QualitySettings.activeColorSpace+"\nmaterials=\n"+string.Join("\n",body.GetComponentsInChildren<Renderer>(true).Where(r=>r.enabled).SelectMany(r=>r.sharedMaterials).Where(m=>m).Distinct().Select(m=>m.name+" | "+(m.shader?m.shader.name:"missing")+" | supported="+(m.shader&&m.shader.isSupported))));
   var manifest=OptionalArg("-creator-scene-catalog");if(!string.IsNullOrEmpty(manifest)){cachedScenes=JsonUtility.FromJson<CachedScenes>(File.ReadAllText(manifest));cachedBundleRoot=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(manifest),"../bundles"));} backgroundRoot=OptionalArg("-creator-backgrounds"); var sceneRoot=OptionalArg("-creator-scene");
   if(!string.IsNullOrEmpty(sceneRoot)) { StartCoroutine(LoadEnvironment(sceneRoot)); return; }
   StartServer();
  } catch(Exception e) { Fail(e); }
 }
 void Fail(Exception e) { if(output!=null) File.WriteAllText(Path.Combine(output,"error.txt"),e.ToString()); Debug.LogException(e); Application.Quit(1); }
 IEnumerator LoadEnvironment(string root) {
  string scenePath=null;
  try {
   foreach(var file in Directory.GetFiles(root,"*.bundle")) { if(Path.GetFileName(file).Equals("shader.bundle",StringComparison.OrdinalIgnoreCase)) continue; var b=AssetBundle.LoadFromFile(file); if(!b) throw new Exception("Cannot load scene dependency: "+file); bundles.Add(b); var filename=Path.GetFileNameWithoutExtension(file);loadedSceneFiles.Add(filename); if(filename.StartsWith("env_3d_adv_") && filename.EndsWith("-00-00-noon")) { string key=filename.Substring("env_3d_adv_".Length).Replace("-00-00-noon",""); var paths=b.GetAllScenePaths(); if(paths.Length==1)scenePaths[key]=paths[0]; } if(filename=="env_3d_adv_trainingroom-00-00-noon") scenePath=b.GetAllScenePaths().Single(); }
   if(scenePath==null) throw new Exception("Training room bundle missing");
  } catch(Exception e) { Fail(e); yield break; }
  var op=SceneManager.LoadSceneAsync(scenePath,LoadSceneMode.Additive); if(op==null) { Fail(new Exception("Scene load failed")); yield break; } yield return op;
  try { var scene=SceneManager.GetSceneByPath(scenePath); if(!scene.isLoaded)throw new Exception("Scene unavailable"); SceneManager.SetActiveScene(scene); currentSceneId="trainingroom"; foreach(var rootObject in scene.GetRootGameObjects()) foreach(var cam in rootObject.GetComponentsInChildren<Camera>(true)) cam.enabled=false; linearRendering.SetScene(scene); StartServer(); } catch(Exception e) { Fail(e); }
 }
 void StartServer() {
   sessionPort=int.Parse(Arg("-creator-port")); connectToHost=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-connect")>=0;
   if(!connectToHost) { listener=new TcpListener(IPAddress.Loopback,sessionPort); listener.Start(); }
   running=true; thread=new Thread(Server){IsBackground=true}; thread.Start(); File.WriteAllText(Path.Combine(output,"ready.txt"),"ready");
   if(Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-capture")>=0) StartCoroutine(CaptureAfterFrames());
 }
 static bool Valid(float[] a) => a!=null && a.Length==3 && a.All(x=>!float.IsNaN(x)&&!float.IsInfinity(x));
 static bool ValidScale(float[] a)=>a==null||a.Length==0||(a.Length==3&&a.All(x=>!float.IsNaN(x)&&!float.IsInfinity(x)&&x>=.01f&&x<=100f));
 static Vector3 ScaleOrOne(float[] a)=>a==null||a.Length==0?Vector3.one:new Vector3(a[0],a[1],a[2]);
 static bool ValidBodyName(string n)=>!string.IsNullOrEmpty(n)&&System.Text.RegularExpressions.Regex.IsMatch(n,"^mdl_chr_[a-z0-9]+-[a-z0-9]+-[a-z0-9]+_body$");
 IEnumerator CaptureAfterFrames() { yield return new WaitForSecondsRealtime(1.5f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(output,"render.png")); }
 void ValidateCommand(Command cmd) { if(cmd==null||cmd.token!=token) throw new Exception("Invalid session"); if(cmd.frameSupersampling<0||cmd.frameSupersampling>2)throw new Exception("Invalid export supersampling"); if(cmd.kind=="state-frame"&&(!cmd.gpuVideo||cmd.exportIndex<0||cmd.exportIndex>=216000||cmd.captureUiLayer||cmd.frameWidth<16||cmd.frameHeight<16||cmd.frameWidth>1920||cmd.frameHeight>1920))throw new Exception("Invalid merged GPU frame");if(cmd.queueFrames!=null&&cmd.queueFrames.Length>0&&cmd.kind!="gpu-export-enqueue")throw new Exception("Unexpected queued frames");if(cmd.renderSettings!=null)cmd.renderSettings.Validate(); if(cmd.kind=="gizmo-test") { if(Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-gizmo-test")<0||cmd.gizmoTestAxis<0||cmd.gizmoTestAxis>2||!new[]{"begin","move","end","key"}.Contains(cmd.gizmoTestPhase)||float.IsNaN(cmd.gizmoTestDelta)||float.IsInfinity(cmd.gizmoTestDelta))throw new Exception("Gizmo test unavailable"); } else if(cmd.kind=="thumbnail") { if(cmd.thumbnailTarget!="actor" && cmd.thumbnailTarget!="scene")throw new Exception("Unknown thumbnail target"); } else if(cmd.kind=="gpu-export-enqueue") {
 if(cmd.queueFrames==null||cmd.queueFrames.Length<1||cmd.queueFrames.Length>4)throw new Exception("Invalid queued frame batch");
 foreach(var frame in cmd.queueFrames){if(frame==null||frame.kind!="state-frame")throw new Exception("Invalid queued state");ValidateCommand(frame);}
 } else if(cmd.kind=="gpu-export-status") {
 } else if(cmd.kind=="gpu-export-start") {
 if(cmd.queueCapacity!=0&&cmd.queueCapacity!=1&&cmd.queueCapacity!=4&&cmd.queueCapacity!=8)throw new Exception("Invalid export queue capacity");
 if(cmd.queueCapacity>0&&(cmd.queueSession==null||cmd.queueSession.Length!=32))throw new Exception("Invalid export queue session"); CreatorGpuVideoExport.ValidateSettings(cmd.frameWidth,cmd.frameHeight,cmd.gpuVideoFps); } else if(cmd.kind=="gpu-export-finish"||cmd.kind=="gpu-export-cancel") { if(cmd.exportIndex<0||cmd.exportIndex>216000)throw new Exception("Invalid GPU export frame count"); } else if(cmd.kind=="frame") { if(cmd.gpuVideo&&(cmd.exportIndex<0||cmd.exportIndex>=216000||cmd.captureUiLayer))throw new Exception("Invalid GPU export frame");if(cmd.frameWidth<16||cmd.frameHeight<16||cmd.frameWidth>1920||cmd.frameHeight>1920)throw new Exception("Invalid frame size"); } else if(!ValidScale(cmd.actorScale)||!ValidScale(cmd.editorSelectedScale)||(cmd.editorToolMode!=null&&cmd.editorToolMode!=""&&!new[]{"move","rotate","scale"}.Contains(cmd.editorToolMode))||!Valid(cmd.actorPosition)||!Valid(cmd.actorRotation)||!Valid(cmd.cameraPosition)||!Valid(cmd.cameraRotation)||float.IsNaN(cmd.fov)||float.IsInfinity(cmd.fov)||cmd.fov<15||cmd.fov>90||float.IsNaN(cmd.motionTime)||float.IsInfinity(cmd.motionTime)||cmd.motionTime<0||cmd.motionTime>3600||float.IsNaN(cmd.idleMotionTime)||float.IsInfinity(cmd.idleMotionTime)||cmd.idleMotionTime<0||cmd.idleMotionTime>3600||(cmd.hasOutlineSettings&&(float.IsNaN(cmd.outlineWidth)||float.IsInfinity(cmd.outlineWidth)||cmd.outlineWidth<0||cmd.outlineWidth>.3f))||(cmd.actorInstances!=null&&(cmd.actorInstances.Length>20||cmd.actorInstances.Any(a=>a==null||string.IsNullOrEmpty(a.id)||a.id.Length>100||!Valid(a.position)||!Valid(a.rotation)||!ValidScale(a.scale)||(cmd.hasArrangement&&(float.IsNaN(a.motionTime)||float.IsInfinity(a.motionTime)||a.motionTime<0||a.motionTime>3600||float.IsNaN(a.idleMotionTime)||float.IsInfinity(a.idleMotionTime)||a.idleMotionTime<0||a.idleMotionTime>3600||float.IsNaN(a.faceWeight)||float.IsInfinity(a.faceWeight)||a.faceWeight<0||a.faceWeight>1||(a.faceShapes!=null&&(a.faceShapes.Length>96||a.faceShapes.Any(f=>f==null||string.IsNullOrEmpty(f.name)||f.name.Length>100||float.IsNaN(f.weight)||float.IsInfinity(f.weight)||f.weight<0||f.weight>1||float.IsNaN(f.time)||float.IsInfinity(f.time)||f.time<0||f.time>3600)||a.faceShapes.Select(f=>f.name).Distinct().Count()!=a.faceShapes.Length)))))))||((cmd.subtitleText?.Length??0)>500)||((cmd.subtitleSpeaker?.Length??0)>100)) throw new Exception("Invalid state"); }
 void Server() { try { using(var client=connectToHost?new TcpClient():listener.AcceptTcpClient()) { if(connectToHost) client.Connect(IPAddress.Loopback,sessionPort); client.NoDelay=true; using(var stream=client.GetStream()) using(var reader=new StreamReader(stream)) using(var writer=new StreamWriter(stream){AutoFlush=true}) { if(connectToHost) writer.WriteLine("creator-session "+token); while(running) { var line=reader.ReadLine(); if(line==null) break; Command cmd=null; try { if(line.Length>1048576) throw new Exception("Message too large"); cmd=JsonUtility.FromJson<Command>(line); ValidateCommand(cmd); var work=new Work{command=cmd,queued=cmd.profileExport?CreatorExportProfiler.Stamp():0,timing=cmd.profileExport?new CreatorExportTiming{frameIndex=cmd.frameIndex,runId=cmd.runId}:null}; pending.Enqueue(work); if(!work.done.Wait((cmd.kind=="frame"||cmd.kind=="state-frame"||cmd.kind=="gpu-export-start"||cmd.kind=="gpu-export-finish"||cmd.kind=="gpu-export-cancel"||cmd.mediaDraws!=null&&cmd.mediaDraws.Length>0)?60000:5000)) throw new Exception("Main thread timeout"); writer.WriteLine(work.result); } catch(Exception ex) { writer.WriteLine(JsonUtility.ToJson(new Reply{id=cmd?.id??0,ok=false,error=ex.Message})); } } } } } catch(Exception e) { if(running) { try{File.WriteAllText(Path.Combine(output,"server-error.txt"),e.ToString());}catch{} Debug.LogException(e); } } }
 static Vector3 Vec(float[] a)=>new Vector3(a[0],a[1],a[2]);
 void Update() { while(pending.TryDequeue(out var w)) ProcessWork(w); }
 void ProcessWork(Work w) { w.started=w.timing==null?0:CreatorExportProfiler.Stamp();if(w.timing!=null)w.timing.queueMs=CreatorExportProfiler.Elapsed(w.queued);if(w.command.kind!="gpu-export-enqueue"&&w.command.kind!="gpu-export-status")CreatorExportProfiler.PreviewEnabled=w.command.profileExport;try { var c=w.command;
 if(c.kind=="gpu-export-enqueue"||c.kind=="gpu-export-status") { HandleExportQueue(w);return; }
 if(exportQueue!=null&&c.kind!="gpu-export-cancel"&&c.kind!="gpu-export-finish"&&w!=exportQueueActive?.Value)throw new Exception("Queued export owns the scene");
 if(c.kind=="state-frame"&&(gpuVideoExport==null||gpuExportBusy||c.exportIndex!=gpuVideoExport.Submitted))throw new Exception("Merged GPU frame session/order invalid");if(c.kind=="gpu-export-start") { if(gpuVideoExport!=null||gpuExportBusy)throw new Exception("GPU export is already active");gpuVideoExport=new CreatorGpuVideoExport(c.frameWidth,c.frameHeight,c.gpuVideoFps,output);BeginGpuPacing();
 if(c.queueCapacity>0){exportQueue=new CreatorExportQueue<Work>(c.queueCapacity);exportQueueSession=c.queueSession;exportQueueError=null;exportQueueClosing=false;exportQueueIdleMs=0;exportQueueIdleStart=CreatorExportProfiler.Stamp();}
w.result=JsonUtility.ToJson(new Reply{id=c.id,ok=true,gpuOutput=gpuVideoExport.OutputPath});CompleteWork(w);return; } if(c.kind=="gpu-export-finish"||c.kind=="gpu-export-cancel") { StartCoroutine(FinishGpuExport(w,c.kind=="gpu-export-cancel"));return; } if(c.kind=="gizmo-test") {editorGizmo.TestInput(c.gizmoTestPhase,c.gizmoTestAxis,c.gizmoTestDelta);w.result=JsonUtility.ToJson(new Reply{id=c.id,ok=true});CompleteWork(w);return;} if(c.kind=="frame") { StartCoroutine(CaptureExportFrame(w)); return; } if(c.kind=="thumbnail") { CaptureThumbnail(c.thumbnailTarget); w.result=JsonUtility.ToJson(new Reply{id=c.id,ok=true}); CompleteWork(w); return; } var physicsMode=ActorPhysicsPlayback.ResolveMode(c.physicsMode,c.physicsEnabled);c.physicsEnabled=physicsMode!=ActorPhysicsMode.None; CreatorCompositionState.Validate(c.composition,c.mediaDraws,uiGraph);SetCodeImages(c.composition);composition=c.composition;
 mediaQuads=c.mediaDraws;previewShot=c.readShot;
 var editNode=c.maskEdit==null?null:composition?.nodes?.FirstOrDefault(n=>n.id==c.maskEdit.layerId);
 var editMask=editNode?.masks?.FirstOrDefault(m=>m.id==c.maskEdit.maskId&&m.enabled);
 maskHandles.Set(editMask,editNode?.layout,editNode!=null?LayerQuad(editNode.id):null);storyEffects.Set(c.postEffects);cameraObject.enabled=composition==null&&!storyEffects.Enabled;linearRendering?.SetKeyLightTime(TimelineTime(c)?.seconds??(c.postEffects!=null?c.postEffects.time:0));if(c.renderSettings!=null)linearRendering.Apply(c.renderSettings);linearRendering?.UpdateBackground(!string.IsNullOrEmpty(backgroundId),arrangementSceneVisible,Separate2DBackground); uiGraph.Set(c.uiDraws);CreatorUIOverlay.Validate(c.uiRects);uiRects=c.uiRects??Array.Empty<CreatorUIRect>();if(c.sceneId!=lastStateSceneId){sceneError=null;lastStateSceneId=c.sceneId;} if(!ValidBlend(c.blendActive,c.blendMotionId,c.blendMotionTime,c.blendWeight)||(c.actorInstances!=null&&c.actorInstances.Any(a=>a==null||!ValidBlend(a.blendActive,a.blendMotionId,a.blendMotionTime,a.blendWeight))))throw new Exception("Invalid motion blend");if(c.sceneProps!=null&&(c.sceneProps.Length>77||c.sceneProps.Any(p=>p==null||ClassroomPropCatalog.Find(p.id)==null||!Valid(p.position)||!Valid(p.rotation)||!ValidScale(p.scale))||c.sceneProps.Select(p=>p.id).Distinct().Count()!=c.sceneProps.Length))throw new Exception("Invalid scene props");requestedSceneProps=c.sceneProps??Array.Empty<SceneProp>();body.transform.SetPositionAndRotation(Vec(c.actorPosition),Quaternion.Euler(Vec(c.actorRotation)));body.transform.localScale=Vector3.Scale(mainBaseScale,ScaleOrOne(c.actorScale)); cameraObject.transform.SetPositionAndRotation(Vec(c.cameraPosition),Quaternion.Euler(Vec(c.cameraRotation))); cameraObject.fieldOfView=c.fov; linearRendering?.SyncKeyLight(); if(c.hasArrangement){cameraObject.cullingMask=c.cameraEnabled?~0:0;cameraObject.backgroundColor=c.cameraEnabled?Color.white:Color.black;arrangementSceneVisible=c.sceneVisible;ApplySceneVisibility();ApplyClassroomChairs();subtitleText=c.subtitleText??"";subtitleSpeaker=c.subtitleSpeaker??"";subtitleColor=c.subtitleColor??"#57576D";subtitleColorEnd=c.subtitleColorEnd??subtitleColor;subtitleNameTextColor=c.subtitleNameTextColor??"#ffffff";CreatorSubtitleRun.Validate(c.subtitleRuns,c.subtitleText);subtitleRuns=c.subtitleRuns;subtitleFontId=c.subtitleFont;subtitleStyle=c.subtitleStyle=="game"?"game":c.subtitleStyle=="subtitle"?"subtitle":"box";} if(c.hasOutlineSettings && actorOutline)actorOutline.settings.width=c.outlineWidth; ApplyMotion(c,physicsMode); ApplyActors(c.actorInstances,c.hasArrangement,c.physicsEnabled,TimelineTime(c),physicsMode); Transform chosen=null;if(c.editorSelectedKind=="actor"&&!string.IsNullOrEmpty(c.editorSelectedId)){if(copies.TryGetValue(c.editorSelectedId,out var selectedCopy)&&selectedCopy)chosen=selectedCopy.transform;else if(c.editorSelectedId=="ttmr")chosen=body.transform;}else if(c.editorSelectedKind=="prop"&&!string.IsNullOrEmpty(c.editorPropId)&&classroomChairs.TryGetValue(c.editorPropId,out var selectedProp))chosen=selectedProp.transform;if(c.editorSelectedKind=="gaze"&&Valid(c.editorGazePoint)){
    var actorKey=c.editorGazeActor??"";
    var gazeRoot=copies.TryGetValue(actorKey,out var gazeCopy)?gazeCopy:actorKey=="ttmr"?body:null;
    var faceKey=actorKey=="ttmr"&&gazeCopy?"ttmr#costume":actorKey;
    Vector3 origin=gazeRoot?gazeRoot.transform.position+gazeRoot.transform.up*1.45f:Vec(c.editorGazePoint);
    if(faceInstances.TryGetValue(faceKey,out var gazeFace)&&gazeFace.gaze!=null)origin=gazeFace.gaze.Eyes;
    chosen=editorGizmo.GazeTarget(Vec(c.editorGazePoint),origin,c.editorPickPoint);
  }
  editorGizmo.Select(c.editorSelectedId,chosen,c.editorCanMove,c.editorSelectedScale);editorGizmo.SetMode(c.editorToolMode);foreach(var solver in mainSolvers)ApplyContactSurfaces(solver,c.physicsEnabled,mainPlayback.Revision,mainPlayback.DisplayTime);
 foreach(var cp in copyPhysics.Values)
  foreach(var solver in cp.solvers)
   ApplyContactSurfaces(solver,c.physicsEnabled,c.hasArrangement?cp.playback.Revision:-1,c.hasArrangement?cp.playback.DisplayTime:mainPlayback.DisplayTime);
  if(!string.IsNullOrEmpty(c.sceneId)&&c.sceneId.StartsWith("2d-")){SetBackground(c.sceneId,c.sceneImageFile);requestedSceneId="";}else{SetBackground("");if(!string.IsNullOrEmpty(c.sceneId))EnsureCachedScene(c.sceneId);requestedSceneId=c.sceneId??"";}if(!sceneBusy&&requestedSceneId!=currentSceneId)StartCoroutine(SwitchScene()); if(!string.IsNullOrEmpty(sceneError))throw new Exception(sceneError);var metrics=new List<PhysicsMetric>();if(Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-proxy-diagnostics")>=0&&c.physicsEnabled){if(cloth)metrics.Add(GetPhysicsMetric("ttmr#base",cloth));if(mainHairCloth)metrics.Add(GetPhysicsMetric("ttmr#hair",mainHairCloth));foreach(var entry in copyPhysics)foreach(var solver in entry.Value.solvers)metrics.Add(GetPhysicsMetric(entry.Key+":"+solver.gameObject.name,solver));}var reply=new Reply{id=c.id,ok=true,sceneReady=!sceneBusy&&(string.IsNullOrEmpty(c.sceneId)||(c.sceneId.StartsWith("2d-")?backgroundId==c.sceneId:currentSceneId==c.sceneId)),sceneId=c.sceneId,physicsMetrics=metrics.ToArray(),gizmoEvent=editorGizmo.TakeEvent(),gizmoToolMode=editorGizmo.TakeMode()};var handleNode=string.IsNullOrEmpty(c.layoutNodeId)?null:composition?.nodes.FirstOrDefault(n=>n.id==c.layoutNodeId&&(n.kind=="world"||n.kind=="ui"||n.kind=="codeUI"||n.kind=="dialogue"));screenMedia.Select(c.mediaSelectedId,c.mediaEditable,c.mediaSnap,handleNode);if(w.timing!=null)w.timing.Add("stateApplyMs",CreatorExportProfiler.Elapsed(w.started));DumpLighting("state");StartCoroutine(CompleteMediaState(w,reply));return; } catch(Exception e) { w.result=JsonUtility.ToJson(new Reply{id=w.command.id,ok=false,error=e.Message}); } CompleteWork(w); }

 void CompleteWork(Work work) {
  work.done.Set();
  if(exportQueueActive?.Value!=work)return;
  var reply=JsonUtility.FromJson<Reply>(work.result);
  exportQueue.Complete(exportQueueActive);exportQueueActive=null;
  if(!reply.ok){exportQueueError=reply.error;exportQueueClosing=true;return;}
  StartQueuedFrame();
 }
 void StartQueuedFrame() {
  if(exportQueue==null||exportQueueClosing||exportQueueActive!=null)return;
  var item=exportQueue.Take();
  if(item==null){if(exportQueueIdleStart==0)exportQueueIdleStart=CreatorExportProfiler.Stamp();return;}
  if(exportQueueIdleStart!=0){exportQueueIdleMs+=CreatorExportProfiler.Elapsed(exportQueueIdleStart);exportQueueIdleStart=0;}
  exportQueueActive=item;ProcessWork(item.Value);
 }
 void HandleExportQueue(Work work) {
  var c=work.command;
  if(exportQueue==null||c.queueSession!=exportQueueSession||exportQueueClosing)throw new Exception(exportQueueError??"Export queue session is not active");
  bool admitted=false;
  if(c.kind=="gpu-export-enqueue") {
   var frames=c.queueFrames;var works=new Work[frames.Length];var sizes=new int[frames.Length];
   for(int i=0;i<frames.Length;i++){
    var frame=frames[i];
    if(frame.exportIndex!=exportQueue.Enqueued+i||frame.exportIndex>=216000||frame.queueSession!=exportQueueSession||frame.frameWidth!=gpuVideoExport.Width||frame.frameHeight!=gpuVideoExport.Height)throw new Exception("Invalid queued frame identity/size");
    sizes[i]=System.Text.Encoding.UTF8.GetByteCount(JsonUtility.ToJson(frame));
    works[i]=new Work{command=frame,queued=frame.profileExport?CreatorExportProfiler.Stamp():0,timing=frame.profileExport?new CreatorExportTiming{frameIndex=frame.frameIndex,runId=frame.runId}:null};
   }
   admitted=exportQueue.TryAdd(frames[0].exportIndex,works,sizes);
  }
  var replies=exportQueue.Drain().Select(x=>JsonUtility.FromJson<Reply>(x.result)).ToArray();
  work.result=JsonUtility.ToJson(new Reply{id=c.id,ok=true,queueSession=exportQueueSession,queueAdmitted=admitted,
   queueEnqueued=exportQueue.Enqueued,queueSubmitted=exportQueue.Completed,queueReported=exportQueue.Reported,
   queuePendingBytes=exportQueue.Bytes,queueHighWater=exportQueue.HighWater,queueByteHighWater=exportQueue.ByteHighWater,
   queueFullCount=exportQueue.FullCount,queueIdleMs=exportQueueIdleMs+(exportQueueIdleStart==0?0:CreatorExportProfiler.Elapsed(exportQueueIdleStart)),queueResults=replies});
  CompleteWork(work);StartQueuedFrame();
 }
 IEnumerator CompleteMediaState(Work work,Reply reply){var started=work.timing==null?0:CreatorExportProfiler.Stamp();yield return screenMedia.Apply(work.command.mediaDraws);if(work.timing!=null){work.timing.Add("mediaWaitMs",CreatorExportProfiler.Elapsed(started));work.timing.totalMs=CreatorExportProfiler.Elapsed(work.started);work.timing.Snapshot();reply.exportTiming=work.timing;}reply.mediaEvent=screenMedia.TakeEvent();reply.maskEvent=maskHandles.Take();
 if(!string.IsNullOrEmpty(work.command.writeShot)){
  var c=work.command;
  while(sceneBusy && string.IsNullOrEmpty(sceneError))yield return null;
  yield return null;
  try {
   if(!shotWorker||!string.IsNullOrEmpty(sceneError)||c.frameWidth<16||c.frameHeight<16||c.frameWidth>1280||c.frameHeight>1280||c.frameWidth*c.frameHeight>921600)throw new Exception(sceneError??"Invalid shot capture");
   editorGizmo.SetVisible(false);storyEffects.Clear();
   var visible=body.GetComponentsInChildren<Renderer>(true).Concat(copies.Values.Where(x=>x).SelectMany(x=>x.GetComponentsInChildren<Renderer>(true))).ToArray();
   shotFrames.Write(c.writeShot,RenderWorldLayer(c.frameWidth,c.frameHeight,visible));
  }catch(Exception ex){reply.ok=false;reply.error=ex.Message;}finally{storyEffects.Clear();editorGizmo.SetVisible(true);}
 }if(screenMedia.Error!=null){reply.ok=false;reply.error=screenMedia.Error;}if(reply.ok&&work.command.kind=="state-frame"){yield return CaptureGpuExportFrame(work);yield break;}work.result=JsonUtility.ToJson(reply);CompleteWork(work);}
 IEnumerator SwitchScene() {
  sceneBusy=true;
  while(requestedSceneId!=currentSceneId) {
   string next=requestedSceneId; var old=!string.IsNullOrEmpty(currentSceneId)&&scenePaths.ContainsKey(currentSceneId)?SceneManager.GetSceneByPath(scenePaths[currentSceneId]):default(Scene);
   if(string.IsNullOrEmpty(next)){
    SceneManager.SetActiveScene(gameObject.scene);linearRendering.ClearScene();currentSceneId="";sceneOriginalVisibility.Clear();classroomChairs.Clear();ApplySceneVisibility();DumpLighting("clearScene");
    if(old.IsValid()&&old.isLoaded)yield return SceneManager.UnloadSceneAsync(old);
    sceneError=null;continue;
   }
   AsyncOperation op=null;try{op=SceneManager.LoadSceneAsync(scenePaths[next],LoadSceneMode.Additive);}catch(Exception e){sceneError=e.Message;}if(op==null){sceneError=sceneError??"Scene load failed";requestedSceneId=currentSceneId;break;} yield return op;
   var scene=SceneManager.GetSceneByPath(scenePaths[next]); if(!scene.isLoaded){sceneError="Scene load failed";requestedSceneId=currentSceneId;break;}
   if(requestedSceneId!=next){yield return SceneManager.UnloadSceneAsync(scene);continue;}
   foreach(var rootObject in scene.GetRootGameObjects()) foreach(var cam in rootObject.GetComponentsInChildren<Camera>(true))cam.enabled=false;
   SceneManager.SetActiveScene(scene); linearRendering.SetScene(scene); currentSceneId=next;sceneOriginalVisibility.Clear();classroomChairs.Clear();ApplySceneVisibility();DumpLighting("sceneSet:"+next);try{ApplyClassroomChairs();sceneError=null;}catch(Exception ex){sceneError=ex.Message;}if(sceneError!=null){if(old.IsValid()&&old.isLoaded)yield return SceneManager.UnloadSceneAsync(old);sceneBusy=false;yield break;}
   if(old.IsValid()&&old.isLoaded)yield return SceneManager.UnloadSceneAsync(old);
  }
  sceneBusy=false;
 }
 void ApplySceneVisibility() {
  linearRendering?.UpdateBackground(!string.IsNullOrEmpty(backgroundId),arrangementSceneVisible,Separate2DBackground);
  if(string.IsNullOrEmpty(currentSceneId)||!scenePaths.ContainsKey(currentSceneId))return;
  var scene=SceneManager.GetSceneByPath(scenePaths[currentSceneId]);if(!scene.IsValid()||!scene.isLoaded)return;
  foreach(var r in scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Renderer>(true))) { if(!sceneOriginalVisibility.ContainsKey(r))sceneOriginalVisibility[r]=r.forceRenderingOff; r.forceRenderingOff=!arrangementSceneVisible||!string.IsNullOrEmpty(backgroundId)||sceneOriginalVisibility[r]; }
 }
 void ApplyClassroomChairs(){
  if(currentSceneId!="classroom"||(requestedSceneProps.Length==0&&classroomChairs.Count==0))return;
  var scene=SceneManager.GetSceneByPath(scenePaths[currentSceneId]);if(!scene.IsValid()||!scene.isLoaded)return;
  var root=scene.GetRootGameObjects().FirstOrDefault(x=>x.name=="cmn-parts");var parent=root?root.transform.Find("env_group_adv_classroom-00/movable"):null;if(!parent||parent.childCount!=13)throw new Exception("Classroom prop hierarchy mismatch");
  foreach(var change in requestedSceneProps){if(classroomChairs.ContainsKey(change.id))continue;var spec=ClassroomPropCatalog.Find(change.id);if(spec==null||spec.groupIndex>=parent.childCount)throw new Exception("Unknown classroom prop: "+change.id);var group=parent.GetChild(spec.groupIndex);if(group.name!=spec.group||spec.index>=group.childCount)throw new Exception("Classroom prop group mismatch: "+change.id);var t=group.GetChild(spec.index);var rs=t.GetComponentsInChildren<Renderer>(true);if(t.name!=spec.name||rs.Length==0||rs.Any(r=>r.isPartOfStaticBatch)||Vector3.Distance(t.position,spec.position)>.01f||Quaternion.Angle(t.rotation,Quaternion.Euler(spec.rotation))>.1f)throw new Exception("Classroom prop identity mismatch: "+change.id);classroomChairs.Add(change.id,new ChairState{transform=t,position=t.position,rotation=t.rotation,scale=t.localScale});}
  foreach(var pair in classroomChairs){var item=pair.Value;var change=requestedSceneProps.FirstOrDefault(x=>x.id==pair.Key);item.transform.SetPositionAndRotation(change==null?item.position:Vec(change.position),change==null?item.rotation:Quaternion.Euler(Vec(change.rotation)));item.transform.localScale=Vector3.Scale(item.scale,change==null?Vector3.one:ScaleOrOne(change.scale));foreach(var r in item.transform.GetComponentsInChildren<Renderer>(true))r.forceRenderingOff=!arrangementSceneVisible||!string.IsNullOrEmpty(backgroundId)||(change!=null&&!change.visible)||(sceneOriginalVisibility.TryGetValue(r,out var original)&&original);}
 }
 void SetActorVisible(GameObject actor,bool visible) { foreach(var r in actor.GetComponentsInChildren<Renderer>(true))r.forceRenderingOff=!visible; }
 // Default body bundle for a roster character. Most characters ship the casual (casl)
 // outfit numbering 0002 as their default; nasr/krnh default to casl-0000. hkne has no
 // casual body in the game data at all, so its school uniform (schl-0000) stands in.
 // The three trainers (trda/trvi/trvo) only ship training outfits, and among those
 // trng-0000 sorts first, so it is their default.
 static string DefaultBodyFor(string code) {
  if(code=="hkne")return "mdl_chr_hkne-schl-0000_body";
  if(code=="nasr"||code=="krnh")return $"mdl_chr_{code}-casl-0000_body";
  if(code=="trda"||code=="trvi"||code=="trvo")return $"mdl_chr_{code}-trng-0000_body";
  return $"mdl_chr_{code}-casl-0002_body";
 }
 CharacterResources GetCharacter(string code) {
  if(roster.TryGetValue(code,out var found))return found;
  if(!allowedCharacters.Contains(code)||!rosterCodes.Contains(code)||string.IsNullOrEmpty(rosterFaceDir))throw new Exception("Local character unavailable: "+code);
  var r=new CharacterResources();var defaultBody=DefaultBodyFor(code);
  r.body=Load(bundleRoot,defaultBody);r.hair=Load(bundleRoot,$"mdl_chr_{code}-base-0000_hair");r.face=Load(bundleRoot,code+"-face-exposed");
  var mesh=r.face.LoadAsset<Mesh>("_CombinedFaceMesh");if(!mesh)throw new Exception("Face mesh missing: "+code);r.original=mesh.vertices;
  var data=JsonUtility.FromJson<FaceData>(File.ReadAllText(Path.Combine(rosterFaceDir,$"mdl_chr_{code}-base-0000_face.json")));r.vertexCount=data?.vertexCount??0;
  if(data==null||data.source!=$"mdl_chr_{code}-base-0000_face"||r.vertexCount!=mesh.vertexCount||data.shapes==null)throw new Exception("Face metadata mismatch: "+code);
  foreach(var shape in data.shapes){if(shape==null||string.IsNullOrEmpty(shape.name)||shape.indices==null||shape.offsets==null||shape.offsets.Length!=shape.indices.Length*3||shape.indices.Any(i=>i<0||i>=r.vertexCount)||shape.offsets.Any(v=>float.IsNaN(v)||float.IsInfinity(v))||r.shapes.ContainsKey(shape.name))throw new Exception("Invalid face metadata: "+code);r.shapes.Add(shape.name,shape);}
  if(!r.shapes.ContainsKey("b_mouth.mouth_001"))throw new Exception("Mouth shape missing: "+code);roster.Add(code,r);return r;
 }
 GameObject CreateCharacter(string code,CostumeEntry costume=null) {
  var r=code=="ttmr"?null:GetCharacter(code);GameObject actor=null;
  try {
   if(costume!=null)foreach(var dependency in costume.dependencies)Load(costumeRoot,dependency);
   var sourceBody=costume!=null?Load(costumeRoot,costume.name):code=="ttmr"?Load(bundleRoot,"mdl_chr_ttmr-casl-0002_body"):r.body;var sourceHair=code=="ttmr"?Load(bundleRoot,"mdl_chr_ttmr-base-0000_hair"):r.hair;var sourceFace=code=="ttmr"?Load(bundleRoot,"ttmr-face-exposed"):r.face;
   actor=Instance(sourceBody);var skin=actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(x=>x.name=="Geo_Body");Restore(skin);var outfitSolver=AttachCopyPhysics(actor,costume!=null?costume.name:sourceBody.name);var head=actor.GetComponentsInChildren<Transform>(true).First(x=>x.name=="Head");var hair=Instance(sourceHair);hair.transform.SetParent(head,false);var hairSolver=hairSwingDir==null?null:AttachCopyPhysics(hair,$"mdl_chr_{code}-base-0000_hair",hairSwingDir);var face=Instance(sourceFace);face.transform.SetParent(head,false);var renderer=face.GetComponentInChildren<MeshRenderer>(true);var mesh=sourceFace.LoadAsset<Mesh>("_CombinedFaceMesh");if(!renderer||!mesh)throw new Exception("Face missing: "+code);var go=new GameObject("face");go.transform.SetParent(actor.transform,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterials=renderer.sharedMaterials;go.transform.SetParent(head,true);renderer.enabled=false;
   BindContacts(outfitSolver,hairSolver,face,go.GetComponent<MeshFilter>(),code);
   ActorHairShadow.Bind(hair,go.GetComponent<MeshRenderer>());
   foreach(var part in actor.GetComponentsInChildren<Renderer>(true))if(part.enabled){if(part is SkinnedMeshRenderer sm)sm.updateWhenOffscreen=true;foreach(var mat in part.sharedMaterials)if(mat){if(!mat.shader||!mat.shader.isSupported)throw new Exception("Unsupported material shader: "+mat.name);}}
   var animator=actor.GetComponent<Animator>()??actor.AddComponent<Animator>();animator.avatar=BuildAvatar(actor);if(!animator.avatar||!animator.avatar.isValid||!animator.avatar.isHuman)throw new Exception("Invalid avatar: "+code);CreatorLinearRendering.PrepareActor(actor);return actor;
  } catch {if(actor)Destroy(actor);throw;}
 }
 void BindContacts(ActorClothPhysics outfit,ActorClothPhysics hair,GameObject face,MeshFilter surface,string code) {
  if(faceSwingDir!=null && (outfit || hair)){
   var name="mdl_chr_"+code+"-base-0000_face";
   var data=JsonUtility.FromJson<ActorClothPhysics.Data>(File.ReadAllText(Path.Combine(faceSwingDir,name+".json")));
   if(data==null || data.source!=name || data.@static==null)throw new Exception("Face collider metadata mismatch: "+code);
   (outfit?outfit:hair).AddFaceColliders(face.transform,data.@static);
  }
  if(outfit && hair){
   hair.AddExternalColliders(outfit);
   hair.hairBodyContact?.BindFace(surface);
  }
  if(hair && faceSwingDir!=null){
   var fringe=hair.gameObject.AddComponent<FringeFaceContact>();
   bool report=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-proxy-diagnostics")>=0;
   if(fringe.Configure(surface,surface.GetComponent<MeshRenderer>().sharedMaterials,report))hair.fringeContact=fringe;
   else Destroy(fringe);
  }
 }
 static void ApplyContactSurfaces(ActorClothPhysics solver,bool enabled,int revision,double clock) {
  if(solver.surfaceCollision)solver.surfaceCollision.SetDisplay(enabled,revision);
  if(solver.fringeContact)solver.fringeContact.SetDisplay(enabled,revision,solver.Mode==ActorPhysicsMode.Hybrid,clock);
  solver.hairBodyContact?.SetDisplay(enabled,revision,clock);
 }
 void SetupSkirtSurface(ActorClothPhysics solver,SkinnedMeshRenderer skin) {
  var surface=solver.gameObject.AddComponent<SkirtSurfaceCollision>();
  bool diagnostics=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-proxy-diagnostics")>=0;
  if(surface.Configure(skin,diagnostics,OptionalArg("-creator-skirt-surface")=="0",solver.SkirtDrivers>0 || solver.ChainLinks>0,solver.OpenGarment))solver.surfaceCollision=surface;
  else Destroy(surface);
 }
 static readonly bool reportFringeRotations=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-fringe-rotations")>=0;
 PhysicsMetric GetPhysicsMetric(string actor,ActorClothPhysics solver) {var m=solver.MeasureContacts();var p=new PhysicsMetric{actor=actor,physicsMode=solver.Mode.ToString().ToLowerInvariant(),quartzDrivers=solver.QuartzDrivers,skirtDrivers=solver.SkirtDrivers,hairDrivers=solver.HairDrivers,chainLinks=solver.ChainLinks,skirtDriverAngle=solver.SkirtDriverAngle,hairDriverAngle=solver.HairDriverAngle,pairs=m.pairs,overlaps=m.overlaps,maxDepth=m.maxDepth,totalDepth=m.totalDepth,headPairs=m.headPairs,torsoPairs=m.torsoPairs,headOverlaps=m.headOverlaps,torsoOverlaps=m.torsoOverlaps,headDepth=m.headDepth,torsoDepth=m.torsoDepth};
  if(solver.fringeContact){var f=solver.fringeContact.current;p.fringeSamples=f.samples;p.fringeBefore=f.before;p.fringeAfter=f.after;p.fringeDepthBefore=f.beforeDepth;p.fringeDepthAfter=f.afterDepth;}
  if(reportFringeRotations && solver.fringeContact)p.fringeRotations=solver.fringeContact.ReadRotations();
  if(solver.surfaceCollision){var surface=solver.surfaceCollision;p.skirtProjectionRan=surface.ProjectionRan;p.surfaceDescription=surface.Description;p.surfaceSamples=surface.after.samples;p.surfaceBefore=surface.before.overlaps;p.surfaceAfter=surface.after.overlaps;p.surfaceDepthBefore=surface.before.totalDepth;p.surfaceDepthAfter=surface.after.totalDepth;p.triangleSamples=surface.after.triangleSamples;p.triangleBefore=surface.before.triangleOverlaps;p.triangleAfter=surface.after.triangleOverlaps;p.triangleDepthBefore=surface.before.triangleDepth;p.triangleDepthAfter=surface.after.triangleDepth;p.lowerTriangleBefore=surface.before.lowerTriangleOverlaps;p.lowerTriangleAfter=surface.after.lowerTriangleOverlaps;}return p;}
 ActorQuartzPose.Profile ReadQuartz(string source) {
  if(string.IsNullOrEmpty(quartzDir))return null;
  var profile=JsonUtility.FromJson<ActorQuartzPose.Profile>(File.ReadAllText(Path.Combine(quartzDir,source+".json")));
  if(profile==null || profile.source!=source || profile.drivers==null || profile.layers==null || profile.limits==null)throw new InvalidDataException("Quartz metadata mismatch: "+source);
  return profile;
 }
 ActorClothPhysics AttachCopyPhysics(GameObject actor,string source,string directory=null) {
  directory=directory??swingDir;if(string.IsNullOrEmpty(directory))return null;var file=Path.Combine(directory,source+".json");if(!File.Exists(file))throw new Exception("Physics metadata missing: "+source);var data=JsonUtility.FromJson<ActorClothPhysics.Data>(File.ReadAllText(file));if(data==null||data.source!=source)throw new Exception("Physics metadata mismatch: "+source);var solver=actor.AddComponent<ActorClothPhysics>();solver.simulateInLateUpdate=false;solver.includeOtherDynamic=true;bool isHair=source.EndsWith("_hair",StringComparison.Ordinal);solver.maxAngle=isHair?12f:20f;solver.refineContacts=Array.IndexOf(Environment.GetCommandLineArgs(),"-creator-refine-contacts")>=0;solver.gravityScale=isHair?.15f:.35f;solver.collisionRadiusScale=.8f;solver.separateClothingLayers=!isHair;solver.layerSeparation=.02f;solver.Configure(actor.transform,data,ReadQuartz(source));if(!isHair)SetupSkirtSurface(solver,actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(x=>x.name=="Geo_Body"));return solver;
 }
 void RemoveCopy(string key) {
  copyPhysics.Remove(key);copyBaseScales.Remove(key);if(copyLayers.TryGetValue(key,out var layers)){layers.Dispose();copyLayers.Remove(key);}
  if(copyGraphs.TryGetValue(key,out var g)){if(g.IsValid())g.Destroy();copyGraphs.Remove(key);copyMotions.Remove(key);copyOutputs.Remove(key);copyMixers.Remove(key);}
  string faceKey=key=="ttmr"?"ttmr#costume":key;if(faceInstances.TryGetValue(faceKey,out var oldFace)){if(oldFace.mesh)Destroy(oldFace.mesh);if(oldFace.decalMesh)Destroy(oldFace.decalMesh);if(oldFace.eyeMaterial)Destroy(oldFace.eyeMaterial);faceInstances.Remove(faceKey);}
  if(copies.TryGetValue(key,out var old)){old.SetActive(false);Destroy(old);copies.Remove(key);}copyCharacters.Remove(key);copyCostumes.Remove(key);
  if(copyAvatars.TryGetValue(key,out var oldAvatar)){if(oldAvatar)Destroy(oldAvatar);copyAvatars.Remove(key);}
 }
 void ApplyActors(ActorState[] actors,bool independent,bool physicsEnabled,ActorPhysicsPlayback.Clock? timelineTime,ActorPhysicsMode mode) {
  if(actors==null)return;
  var wanted=new HashSet<string>(actors.Select(a=>a.id));
  foreach(var key in copies.Keys.Where(k=>!wanted.Contains(k)).ToArray()) RemoveCopy(key);
  foreach(var a in actors) {
   var code=string.IsNullOrEmpty(a.characterId)?"ttmr":a.characterId;if(code!="ttmr"&&!allowedCharacters.Contains(code))throw new Exception("Unknown character: "+code);if(a.id=="ttmr"&&code!="ttmr")throw new Exception("Invalid main character");
   string costumeId=a.costumeId??"";CostumeEntry costume=null;if(costumeId!=""&&(!costumes.TryGetValue(costumeId,out costume)||costume.character!=code))throw new Exception("Costume unavailable or character mismatch: "+costumeId);
   if(a.id=="ttmr"&&costume==null){if(copies.ContainsKey(a.id))RemoveCopy(a.id);if(independent){ApplyFace(a.id,body,a.faceWeight,a.faceShapes,"ttmr");SetActorVisible(body,a.visible);}continue;}
   if(copies.ContainsKey(a.id)&&copyCharacters[a.id]!=code)throw new Exception("Character identity changed for actor: "+a.id);
   if(copies.ContainsKey(a.id)&&copyCostumes[a.id]!=costumeId)RemoveCopy(a.id);
   if(!copies.TryGetValue(a.id,out var clone)) { clone=CreateCharacter(code,costume);
    copyCharacters[a.id]=code;copyCostumes[a.id]=costumeId;copyAvatars[a.id]=clone.GetComponent<Animator>().avatar;
    SceneManager.MoveGameObjectToScene(clone,body.scene);clone.name="Creator actor "+a.id;
    var physical=clone.GetComponentsInChildren<ActorClothPhysics>(true);
    if(physical.Length>0)copyPhysics[a.id]=new CopyPhysics{solvers=physical};
    var animator=clone.GetComponent<Animator>(); if(animator&&clip) { animator.enabled=true;animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;var cg=PlayableGraph.Create("Creator actor "+a.id);cg.SetTimeUpdateMode(DirectorUpdateMode.Manual);var map=motionClips.ToDictionary(k=>k.Key,k=>CreateMotionPlayable(cg,k.Value));var co=AnimationPlayableOutput.Create(cg,"motion",animator);co.SetSourcePlayable(map["shy"]);cg.Play();copyGraphs[a.id]=cg;copyMotions[a.id]=map;copyOutputs[a.id]=co;copyMixers[a.id]=AnimationMixerPlayable.Create(cg,2);copyLayers[a.id]=new CreatorAnimationLayers(cg); } copyBaseScales[a.id]=clone.transform.localScale;copies[a.id]=clone; }
   if(a.id=="ttmr")SetActorVisible(body,false);
   clone.transform.SetPositionAndRotation(Vec(a.position),Quaternion.Euler(Vec(a.rotation)));clone.transform.localScale=Vector3.Scale(copyBaseScales[a.id],ScaleOrOne(a.scale));
   if(independent && copyGraphs.TryGetValue(a.id,out var actorGraph)) { var motionId=MotionChoice(a.motionActive,a.motionId,a.idleMotionId);EnsureMotion(motionId);if(!copyMotions[a.id].TryGetValue(motionId,out var actorMotion)){actorMotion=CreateMotionPlayable(actorGraph,motionClips[motionId]);copyMotions[a.id].Add(motionId,actorMotion);}var actorClip=motionClips[motionId];float target=MotionPosition(a.motionActive,a.motionTime,a.idleMotionTime,actorClip);
    AnimationClipPlayable prior=default;bool blend=(!physicsEnabled || mode==ActorPhysicsMode.Hybrid)&&a.blendActive&&!a.motionActive&&a.blendMotionId!=motionId;
    if(blend){EnsureMotion(a.blendMotionId);if(!copyMotions[a.id].TryGetValue(a.blendMotionId,out prior)){prior=CreateMotionPlayable(actorGraph,motionClips[a.blendMotionId]);copyMotions[a.id].Add(a.blendMotionId,prior);}}
    float blendTime=a.blendMotionTime, blendWeight=a.blendWeight;
    void SampleBlend(float time,float weight){blendTime=time;blendWeight=weight;}
    var gaze=PrepareGaze(a.id=="ttmr"?"ttmr#costume":a.id,clone,a,code);
    void Evaluate(float t,CreatorMotionLayer[] layers){gaze?.Restore();copyLayers[a.id].DetachBase();if(blend)SampleBlended(actorGraph,copyOutputs[a.id],copyMixers[a.id],actorMotion,t,prior,blendTime,blendWeight);else{ClearBlend(actorGraph,copyMixers[a.id]);copyOutputs[a.id].SetSourcePlayable(actorMotion);actorMotion.SetTime(t);}copyLayers[a.id].Evaluate(copyOutputs[a.id],blend?(Playable)copyMixers[a.id]:(Playable)actorMotion,layers,ResolveLayerClip,IsNativeAdditive);gaze?.Sample();}
    if(copyPhysics.TryGetValue(a.id,out var cp)){
     bool quiet=code=="ttmr"&&(costume==null||costume.name=="mdl_chr_ttmr-casl-0002_body")&&!a.motionActive&&!blend&&actorClip.name==QuietIdle;foreach(var solver in cp.solvers.Where(x=>x.gameObject==clone))solver.skirtMaxAngle=quiet?2f:-1f;
     var clock=timelineTime ?? ActorPhysicsPlayback.Clock.FromLegacyTime(a.idleMotionTime>0?a.idleMotionTime:a.motionTime);
     var blendPose=blend?new ActorPhysicsPlayback.BlendPose{motion=a.blendMotionId,time=blendTime,weight=blendWeight}:default;
     cp.playback.Apply(physicsEnabled,clock,motionId,target,actorClip.length,
                       a.motionLayers,clone.transform,cp.solvers,Evaluate,a.placementId,mode,blendPose,blend?SampleBlend:(Action<float,float>)null,gaze);
    }else Evaluate(target,a.motionLayers);
   }
   else { var from=body.GetComponentsInChildren<Transform>(true);var to=clone.GetComponentsInChildren<Transform>(true);if(from.Length==to.Length)for(int i=1;i<from.Length;i++){to[i].localPosition=from[i].localPosition;to[i].localRotation=from[i].localRotation;to[i].localScale=from[i].localScale;} }
   if(independent){ApplyFace(a.id=="ttmr"?"ttmr#costume":a.id,clone,a.faceWeight,a.faceShapes,code);SetActorVisible(clone,a.visible);}
   clone.transform.SetPositionAndRotation(Vec(a.position),Quaternion.Euler(Vec(a.rotation)));clone.transform.localScale=Vector3.Scale(copyBaseScales[a.id],ScaleOrOne(a.scale));
  }
 }
 static Vector2 AuthoredEyes(FaceWeight[] shapes){
  float Weight(string n)=>shapes?.FirstOrDefault(x=>x.name==n)?.weight??0;
  return new Vector2(6*(Weight("bone.EyesRight")-Weight("bone.EyesLeft")),5*(Weight("bone.EyesUp")-Weight("bone.EyesDown")));
 }
 CreatorGazePose PrepareGaze(string id,GameObject actor,ActorState pose,string code){
  faceInstances.TryGetValue(id,out var instance);
  var layers=pose?.gaze;
  if(layers!=null&&layers.Length>0&&instance?.gaze==null){
   if(instance==null){
    ApplyFace(id,actor,pose.faceWeight,pose.faceShapes,code);
    if(!faceInstances.TryGetValue(id,out instance))return null;
   }
   var face=instance.faceRenderer.transform;
   var center=instance.eyeBinds==null?face.InverseTransformPoint(face.parent.position+actor.transform.up*.075f):
     (instance.eyeBinds[1].inverse.MultiplyPoint3x4(Vector3.zero)+instance.eyeBinds[2].inverse.MultiplyPoint3x4(Vector3.zero))*.5f;
   instance.gaze=new CreatorGazePose(actor.transform,face,center);
  }
  var rig=instance?.gaze;
  rig?.Configure(layers,layers!=null&&layers.Length>0?AuthoredEyes(pose.faceShapes):Vector2.zero);
  return rig;
 }
 void ApplyFace(string id,GameObject actor,float weight,FaceWeight[] requested,string code) {
  var resource=code=="ttmr"?null:GetCharacter(code);var shapes=resource==null?faceShapes:resource.shapes;var original=resource==null?faceOriginal:resource.original;int vertexCount=resource==null?faceVertexCount:resource.vertexCount;
  if(mouthShape==null)return;
  var active=requested??new[]{new FaceWeight{name="b_mouth.mouth_001",weight=weight}};
  foreach(var item in active)if(!shapes.ContainsKey(item.name)&&!(decalDataDir!=null&&item.name.StartsWith("decal."))&&!(roundEyesDir!=null&&item.name=="effect.RoundEyes")&&!(headEffectDir!=null&&new[]{"effect.Gloom","effect.Drool"}.Contains(item.name))&&!(eyeMaterialDir!=null&&new[]{"eyeMaterial.NoHighlight","eyeMaterial.Sparkle","eyeMaterial.SparkleSmall","eyeMaterial.Kiran","eyeMaterial.Move","eyeMaterial.Heart"}.Contains(item.name))&&!(faceBoneDir!=null&&new[]{"bone.EyesLeft","bone.EyesRight","bone.EyesUp","bone.EyesDown"}.Contains(item.name)))throw new Exception("Face shape unavailable: "+item.name);
  if(!faceInstances.TryGetValue(id,out var instance)) {
   var filter=actor.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(x=>x.name=="face");if(!filter||!filter.sharedMesh||filter.sharedMesh.vertexCount!=vertexCount)throw new Exception("Face mesh mismatch");
   var copy=Instantiate(filter.sharedMesh);filter.sharedMesh=copy;var renderer=filter.GetComponent<MeshRenderer>();var mats=renderer.sharedMaterials;int eye=Array.FindIndex(mats,m=>m&&(m.name=="m_eye"||m.name.StartsWith("m_eye (Instance)")));if(eyeMaterialDir!=null&&eye<0)throw new Exception("Eye material missing: "+code);var originalEye=code=="ttmr"?mainOriginalEye:eye>=0?mats[eye]:null;if(eye>=0&&originalEye){mats[eye]=originalEye;renderer.sharedMaterials=mats;}instance=new FaceInstance{fringe=actor.GetComponentInChildren<FringeFaceContact>(true),mesh=copy,original=(Vector3[])original.Clone(),faceRenderer=renderer,eyeMaterialIndex=eye,originalEye=originalEye};faceInstances.Add(id,instance);
   if(decalDataDir!=null)SetupFaceDecals(actor,filter,instance,code);
   if(roundEyesDir!=null&&File.Exists(Path.Combine(roundEyesDir,code+"-l.bundle"))&&File.Exists(Path.Combine(roundEyesDir,code+"-r.bundle")))SetupRoundEyes(actor,instance,code);
   if(faceBoneDir!=null)SetupFaceBones(instance,code,vertexCount);
  }
  var rig=instance.gaze;
  var eyeAngles=rig!=null&&rig.Active?rig.EyeAngles:AuthoredEyes(active);
  var key=string.Join("|",active.Select(x=>x.name+":"+x.weight.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+(x.name.StartsWith("eyeMaterial.")?":"+x.time.ToString("R",System.Globalization.CultureInfo.InvariantCulture):"")));if(rig!=null&&rig.Active)key+="|gaze:"+eyeAngles.x.ToString("R")+","+eyeAngles.y.ToString("R");if(instance.last==key)return;
  var vertices=(Vector3[])instance.original.Clone();
  bool roundEyeActive=instance.roundEyes!=null&&active.Any(x=>x.name=="effect.RoundEyes"&&x.weight>=.5f);
  void ApplyShape(FaceShape shape,float amount){for(int i=0;i<shape.indices.Length;i++){int j=shape.indices[i];vertices[j]+=new Vector3(shape.offsets[i*3],shape.offsets[i*3+1],shape.offsets[i*3+2])*amount;}}
  foreach(var item in active){if(item.name.StartsWith("decal.")||item.name.StartsWith("bone.")||item.name.StartsWith("effect.")||item.name.StartsWith("eyeMaterial.")||(roundEyeActive&&(item.name.StartsWith("b_eye.")||item.name.StartsWith("b_iris."))))continue;ApplyShape(shapes[item.name],item.weight);}
  if(roundEyeActive){if(!shapes.TryGetValue("b_eye.eye_014",out var hideEyes))throw new Exception("Original eye hiding shape unavailable");ApplyShape(hideEyes,1);}
  if(!roundEyeActive&&instance.boneData!=null){float yaw=eyeAngles.x,pitch=-eyeAngles.y;if(Mathf.Abs(yaw)+Mathf.Abs(pitch)>.0001f){var rotate=Matrix4x4.Rotate(Quaternion.Euler(pitch,yaw,0));var matrices=new[]{Matrix4x4.identity,instance.eyeBinds[1].inverse*rotate*instance.eyeBinds[1],instance.eyeBinds[2].inverse*rotate*instance.eyeBinds[2]};foreach(var w in instance.boneData.eyeWeights){var p=vertices[w.vertex];vertices[w.vertex]+=(matrices[w.bone].MultiplyPoint3x4(p)-p)*w.weight;}}}
  foreach(var d in instance.decals){var item=active.FirstOrDefault(x=>x.name=="decal."+d.Key);d.Value.weight=item==null?0:item.weight;}
  if(instance.roundEyes!=null)foreach(var go in instance.roundEyes)go.SetActive(roundEyeActive);
  foreach(var item in active.Where(x=>x.name=="effect.Gloom"||x.name=="effect.Drool")){var effect=item.name.Substring(7);if(!instance.headEffects.ContainsKey(effect))instance.headEffects.Add(effect,CreateFaceEffect(actor,headEffectDir,code+"-"+effect,"effectprefab"));}
  foreach(var effect in instance.headEffects){var item=active.FirstOrDefault(x=>x.name=="effect."+effect.Key);effect.Value.SetActive(item!=null&&item.weight>=.5f);}
  if(eyeMaterialDir!=null)ApplyEyeMaterial(instance,code,active.LastOrDefault(x=>x.name.StartsWith("eyeMaterial.")&&x.weight>=.5f));
  instance.mesh.vertices=vertices;instance.mesh.RecalculateBounds();if(instance.fringe)instance.fringe.SetFacePose(vertices);if(instance.decalMesh){instance.decalMesh.vertices=vertices;instance.decalMesh.RecalculateBounds();}instance.last=key;
 }
 void ApplyEyeMaterial(FaceInstance instance,string code,FaceWeight effect) {
  var renderer=instance.faceRenderer;var mats=renderer.sharedMaterials;int index=instance.eyeMaterialIndex;if(index<0||!instance.originalEye)throw new Exception("Eye material missing: "+code);
  if(effect==null){if(mats[index]!=instance.originalEye){mats[index]=instance.originalEye;renderer.sharedMaterials=mats;}return;}
  if(float.IsNaN(effect.time)||float.IsInfinity(effect.time)||effect.time<0||effect.time>3600)throw new Exception("Invalid eye material time");
  string name=effect.name.Substring("eyeMaterial.".Length),file=code+"-"+name;if(!eyeMaterialResources.TryGetValue(file,out var resource)){var metadata=JsonUtility.FromJson<EyeMaterialData>(File.ReadAllText(Path.Combine(eyeMaterialDir,file+".json")));if(metadata==null||metadata.code!=code||metadata.effect!=name||metadata.tileX<1||metadata.tileX>8||metadata.tileY<1||metadata.tileY>8||metadata.fps<1||metadata.fps>60)throw new Exception("Invalid eye effect metadata");var bundle=Load(eyeMaterialDir,file);var textures=new[]{"col","sdw","def"}.Select(asset=>bundle.LoadAsset<Texture2D>(asset)).ToArray();if(textures.Any(t=>!t))throw new Exception("Eye effect texture missing: "+file);resource=new EyeMaterialResource{data=metadata,textures=textures};eyeMaterialResources.Add(file,resource);}
  var data=resource.data;if(!instance.eyeMaterial)instance.eyeMaterial=new Material(instance.originalEye);var mat=instance.eyeMaterial;
  var texNames=new[]{"_BaseMap","_ShadeMap","_DefMap"};int frame=(int)Math.Floor(effect.time*data.fps+0.0001)%(data.tileX*data.tileY);var scale=new Vector2(1f/data.tileX,1f/data.tileY);var offset=new Vector2((frame%data.tileX)*scale.x,(data.tileY-1-frame/data.tileX)*scale.y);
  for(int i=0;i<texNames.Length;i++){mat.SetTexture(texNames[i],resource.textures[i]);mat.SetTextureScale(texNames[i],scale);mat.SetTextureOffset(texNames[i],offset);}
  if(mats[index]!=mat){mats[index]=mat;renderer.sharedMaterials=mats;}
 }
 void SetupRoundEyes(GameObject actor,FaceInstance instance,string code) {
  instance.roundEyes=new GameObject[2];int i=0;
  foreach(var side in new[]{"l","r"})instance.roundEyes[i++]=CreateFaceEffect(actor,roundEyesDir,code+"-"+side,"roundeye");
 }
 GameObject CreateFaceEffect(GameObject actor,string directory,string file,string asset) {
  var head=actor.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="Head_Face");if(!head)throw new Exception("Face root missing");
  if(!roundEyeShader)throw new Exception("Round eye alpha shader missing");
  var prefab=Load(directory,file).LoadAsset<GameObject>(asset);if(!prefab)throw new Exception("Face effect prefab missing: "+file);var go=Instantiate(prefab);go.transform.SetParent(head,false);var materials=new List<Material>();foreach(var renderer in go.GetComponentsInChildren<Renderer>(true)){renderer.sharedMaterials=renderer.sharedMaterials.Select(source=>{var tex=source?source.GetTexture("_BaseMap"):null;if(!tex)throw new Exception("Face effect texture missing: "+file);var mat=new Material(roundEyeShader);mat.SetTexture("_BaseMap",tex);materials.Add(mat);return mat;}).ToArray();}go.AddComponent<CreatorRoundEyeMarker>().materials=materials.ToArray();go.SetActive(false);return go;
 }
 void SetupFaceBones(FaceInstance instance,string code,int vertexCount) {
  var data=JsonUtility.FromJson<FaceBoneData>(File.ReadAllText(Path.Combine(faceBoneDir,code+".json")));
  if(data==null||data.source!=$"mdl_chr_{code}-base-0000_face"||data.vertexCount!=vertexCount||data.bindposes==null||data.bindposes.Length<3||data.eyeWeights==null||data.eyeWeights.Any(w=>w.vertex<0||w.vertex>=vertexCount||w.bone<1||w.bone>2||w.weight<0||w.weight>1))throw new Exception("Invalid face bone metadata: "+code);
  instance.eyeBinds=new Matrix4x4[3];for(int b=1;b<=2;b++){var src=data.bindposes[b].values;if(src==null||src.Length!=16||src.Any(v=>float.IsNaN(v)||float.IsInfinity(v)))throw new Exception("Invalid face bone bind pose");var m=new Matrix4x4();for(int r=0;r<4;r++)for(int c=0;c<4;c++)m[r,c]=src[r*4+c];instance.eyeBinds[b]=m;}instance.boneData=data;
 }
 void SetupFaceDecals(GameObject actor,MeshFilter filter,FaceInstance instance,string code) {
  var path=Path.Combine(decalDataDir,code+".json");var data=JsonUtility.FromJson<DecalData>(File.ReadAllText(path));
  if(data==null||data.source!=$"mdl_chr_{code}-base-0000_face"||data.projectors==null||data.projectors.Length!=8)throw new Exception("Invalid face decal metadata: "+code);
  var source=Load(bundleRoot,"m_fdc").LoadAsset<Material>("m_fdc");var atlas=source?source.GetTexture("_BaseMap"):null;if(!atlas||!faceDecalShader)throw new Exception("Face decal atlas or shader unavailable");
  var originalMaterials=filter.GetComponent<MeshRenderer>().sharedMaterials;
  instance.decalMesh=Instantiate(filter.sharedMesh);for(int i=0;i<instance.decalMesh.subMeshCount;i++)if(i>=originalMaterials.Length||!originalMaterials[i]||!originalMaterials[i].name.StartsWith("m_fce"))instance.decalMesh.SetIndices(Array.Empty<int>(),MeshTopology.Triangles,i);
  foreach(var def in data.projectors){var node=actor.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name==def.name&&t.parent&&t.parent.name=="FacialDecal");if(!node||instance.decals.ContainsKey(def.name))throw new Exception("Face decal node missing: "+def.name);var go=new GameObject("FaceDecal-"+def.name);go.transform.SetParent(filter.transform,false);go.AddComponent<MeshFilter>().sharedMesh=instance.decalMesh;var renderer=go.AddComponent<MeshRenderer>();var mat=new Material(faceDecalShader);mat.SetTexture("_BaseMap",atlas);renderer.sharedMaterials=originalMaterials.Select(m=>mat).ToArray();renderer.enabled=false;var decal=go.AddComponent<CreatorFaceDecal>();decal.projector=node;decal.uvScale=def.uvScale;decal.uvBias=def.uvBias;decal.pivot=def.pivot;decal.size=def.size;decal.inheritScale=def.scaleMode==1;decal.material=mat;decal.Configure();instance.decals.Add(def.name,decal);}
 }
 bool gpuPacingSaved; int gpuPreviousRate,gpuPreviousVSync;
 void BeginGpuPacing(){if(gpuPacingSaved)return;gpuPreviousRate=Application.targetFrameRate;gpuPreviousVSync=QualitySettings.vSyncCount;gpuPacingSaved=true;QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;}
 void RestoreGpuPacing(){if(!gpuPacingSaved)return;Application.targetFrameRate=gpuPreviousRate;QualitySettings.vSyncCount=gpuPreviousVSync;gpuPacingSaved=false;}
 void CompleteGpuReply(Work work,int accepted,int completed,string path) {
  if(work.timing!=null){work.timing.totalMs=CreatorExportProfiler.Elapsed(work.started);work.timing.Snapshot();}
  work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=true,gpuAccepted=accepted,gpuCompleted=completed,gpuOutput=path,exportTargetFrameRate=Application.targetFrameRate,exportVSyncCount=QualitySettings.vSyncCount,sceneId=work.command.sceneId,sceneReady=!sceneBusy,exportTiming=work.timing});CompleteWork(work);
 }
 void FailGpuExport(Work work,string message) {
  RestoreGpuPacing();
  if(gpuVideoExport!=null){gpuVideoExport.Fault(message);try{gpuVideoExport.Dispose();}catch(Exception e){Debug.LogException(e);}gpuVideoExport=null;}
  gpuExportBusy=false;work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error=message});CompleteWork(work);
 }
 IEnumerator CaptureGpuExportFrame(Work work) {
  if(gpuExportBusy){work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error="GPU export operation is already pending"});CompleteWork(work);yield break;}
  gpuExportBusy=true;var deadline=Time.realtimeSinceStartupAsDouble+45;var waitStart=CreatorExportProfiler.Stamp();
  while(sceneBusy||(!string.IsNullOrEmpty(requestedSceneId)&&requestedSceneId!=currentSceneId)) {
   if(!string.IsNullOrEmpty(sceneError)||Time.realtimeSinceStartupAsDouble>deadline){FailGpuExport(work,sceneError??"GPU export scene wait timed out");yield break;}
   yield return null;
  }
  if(!string.IsNullOrEmpty(sceneError)){FailGpuExport(work,sceneError);yield break;}
  if(work.timing!=null)work.timing.Add("sceneWaitMs",CreatorExportProfiler.Elapsed(waitStart));waitStart=CreatorExportProfiler.Stamp();
  // Keep the current scene/animation settle contract during this first PoC.
  yield return null;
  if(work.timing!=null)work.timing.Add("settleWaitMs",CreatorExportProfiler.Elapsed(waitStart));
  string failure=null;
  try{SubmitGpuExportFrame(work);}catch(Exception e){failure=e.Message;}
  if(failure!=null){FailGpuExport(work,failure);yield break;}
  waitStart=CreatorExportProfiler.Stamp();int accepted=0,completed=0;
  while(true) {
   try{accepted=gpuVideoExport.Accepted;completed=gpuVideoExport.Completed;}catch(Exception e){failure=e.Message;}
   if(failure!=null){FailGpuExport(work,failure);yield break;}
   if(accepted>=work.command.exportIndex+1)break;
   if(Time.realtimeSinceStartupAsDouble>deadline){FailGpuExport(work,"GPU export render callback timed out; restart the Player");yield break;}
   yield return null;
  }
  if(work.timing!=null)work.timing.Add("gpuAcceptWaitMs",CreatorExportProfiler.Elapsed(waitStart));
  gpuExportBusy=false;CompleteGpuReply(work,accepted,completed,gpuVideoExport.OutputPath);
 }
 void SubmitGpuExportFrame(Work work) {
  if(gpuVideoExport==null)throw new Exception("GPU export has not started");
  var c=work.command;
  if(c.frameWidth!=gpuVideoExport.Width||c.frameHeight!=gpuVideoExport.Height)throw new Exception("GPU export frame size changed");
  if(c.captureUiLayer||composition==null&&!storyEffects.Enabled)throw new Exception("GPU export requires the native final composition");
  var previous=RenderTexture.active;var oldTarget=cameraObject.targetTexture;var oldScale=exportWorldScale;RenderTexture rt=null;
  CreatorExportProfiler.Current=work.timing;
  try {
   exportWorldScale=Math.Max(1,c.frameSupersampling);
   if(!c.includeEditorGizmo)editorGizmo.SetVisible(false);
   rt=new RenderTexture(c.frameWidth,c.frameHeight,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);rt.antiAliasing=1;cameraObject.targetTexture=rt;FitBackground();linearRendering?.SyncKeyLight();
   if(!c.skipPreRender&&exportWorldScale==1){using(CreatorExportProfiler.Measure("preRenderMs"))cameraObject.Render();}else work.timing?.Count("preRenderSkipped");
   using(CreatorExportProfiler.Measure("effectsClearMs"))storyEffects.Clear();
   RenderTexture story;using(CreatorExportProfiler.Measure("storyMs"))story=RenderStory(c.frameWidth,c.frameHeight);
   gpuVideoExport.Submit(story,c.exportIndex);
  }finally{exportWorldScale=oldScale;CreatorExportProfiler.Current=null;editorGizmo.SetVisible(true);cameraObject.targetTexture=oldTarget;RenderTexture.active=previous;if(rt){rt.Release();Destroy(rt);}}
 }
 IEnumerator FinishGpuExport(Work work,bool cancel) {
  if(exportQueue!=null){
   if(work.command.queueSession!=exportQueueSession){work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error="Stale export queue session"});CompleteWork(work);yield break;}
   exportQueueClosing=true;
   // The current state/media/capture coroutine is the sole scene owner. Let it
   // finish before native drain/dispose; pending states will never be applied.
   while(exportQueueActive!=null)yield return null;
   if(!cancel&&(exportQueue.Reported!=work.command.exportIndex||exportQueue.Completed!=exportQueue.Enqueued)){work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error="Export queue is incomplete"});CompleteWork(work);yield break;}
   exportQueue=null;exportQueueSession=null;exportQueueError=null;
  }

  if(gpuExportBusy){work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error="GPU export operation is already pending"});CompleteWork(work);yield break;}
  if(gpuVideoExport==null){if(cancel)CompleteGpuReply(work,0,0,null);else{work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error="GPU export has not started"});CompleteWork(work);}yield break;}
  gpuExportBusy=true;var deadline=Time.realtimeSinceStartupAsDouble+45;var started=CreatorExportProfiler.Stamp();int accepted=0,completed=0;string failure=null;
  while(true) {
   try{accepted=gpuVideoExport.Accepted;completed=gpuVideoExport.Completed;}catch(Exception e){failure=e.Message;}
   if(failure!=null){FailGpuExport(work,failure);yield break;}
   if(accepted==gpuVideoExport.Submitted&&completed==gpuVideoExport.Submitted)break;
   if(Time.realtimeSinceStartupAsDouble>deadline){FailGpuExport(work,"GPU export drain timed out; restart the Player");yield break;}
   yield return null;
  }
  if(!cancel&&work.command.exportIndex>0&&work.command.exportIndex!=accepted){FailGpuExport(work,"GPU export frame count is incomplete");yield break;}
  string path=gpuVideoExport.OutputPath;
  try{gpuVideoExport.Dispose();gpuVideoExport=null;}catch(Exception e){failure=e.Message;}finally{RestoreGpuPacing();}
  if(failure!=null){FailGpuExport(work,failure);yield break;}
  if(work.timing!=null)work.timing.Add("gpuDrainMs",CreatorExportProfiler.Elapsed(started));
  gpuExportBusy=false;CompleteGpuReply(work,accepted,completed,path);
 }
 IEnumerator CaptureExportFrame(Work work) {
  if(work.command.gpuVideo){yield return CaptureGpuExportFrame(work);yield break;}
  var waitStart=work.timing==null?0:CreatorExportProfiler.Stamp();
  while(sceneBusy || (!string.IsNullOrEmpty(requestedSceneId) && requestedSceneId!=currentSceneId)){if(!string.IsNullOrEmpty(sceneError)){work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error=sceneError});CompleteWork(work);yield break;}yield return null;}
  if(!string.IsNullOrEmpty(sceneError)){work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error=sceneError});CompleteWork(work);yield break;}
  if(work.timing!=null)work.timing.Add("sceneWaitMs",CreatorExportProfiler.Elapsed(waitStart));waitStart=work.timing==null?0:CreatorExportProfiler.Stamp();
  yield return null;
  if(work.timing!=null)work.timing.Add("settleWaitMs",CreatorExportProfiler.Elapsed(waitStart));
  CreatorExportProfiler.Current=work.timing;
  var previous=RenderTexture.active; RenderTexture rt=null,downsample=null; Texture2D image=null; var oldTarget=cameraObject.targetTexture;var oldScale=exportWorldScale;
  try {
   exportWorldScale=Math.Max(1,work.command.frameSupersampling);bool nativeComposition=composition!=null||storyEffects.Enabled;
   int width=work.command.frameWidth,height=work.command.frameHeight;if(!work.command.includeEditorGizmo)editorGizmo.SetVisible(false);
   int captureScale=nativeComposition?1:exportWorldScale;
   rt=new RenderTexture(width*captureScale,height*captureScale,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);rt.antiAliasing=linearRendering.Settings.MsaaSamples;cameraObject.targetTexture=rt;FitBackground();linearRendering?.SyncKeyLight();if(!nativeComposition||!work.command.skipPreRender&&exportWorldScale==1){using(CreatorExportProfiler.Measure("preRenderMs"))cameraObject.Render();}else if(work.timing!=null)work.timing.Count("preRenderSkipped");RenderTexture.active=rt;
   if(composition!=null||storyEffects.Enabled){using(CreatorExportProfiler.Measure("effectsClearMs"))storyEffects.Clear();RenderTexture story;using(CreatorExportProfiler.Measure("storyMs"))story=RenderStoryFrame(width,height,work.command.previewCapture);using(CreatorExportProfiler.Measure("readDisplayMs")){image=CreatorLinearRendering.ReadDisplay(story,work.command.gpuColor);}}else{RenderTexture display=rt;if(exportWorldScale>1){downsample=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);rt.filterMode=FilterMode.Bilinear;Graphics.Blit(rt,downsample);display=downsample;}using(CreatorExportProfiler.Measure("readDisplayMs")){image=CreatorLinearRendering.ReadDisplay(display,work.command.gpuColor);}using(CreatorExportProfiler.Measure("mediaCompositeMs"))screenMedia.Composite(image);}
   if(work.command.includeUiOverlay&&composition==null&&!storyEffects.Enabled){using(CreatorExportProfiler.Measure("uiOverlayMs")){CreatorUIOverlay.Composite(image,uiRects);uiGraph.Composite(image);}}if(work.command.captureUiLayer){using(CreatorExportProfiler.Measure("uiCaptureMs"))uiGraph.Capture(Path.Combine(output,"export-ui.png"),width,height);}byte[] png;using(CreatorExportProfiler.Measure("pngMs"))png=image.EncodeToPNG();using(CreatorExportProfiler.Measure("fileWriteMs"))File.WriteAllBytes(Path.Combine(output,"export-frame.png"),png);if(work.timing!=null){work.timing.totalMs=CreatorExportProfiler.Elapsed(work.started);work.timing.Snapshot();}work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=true,exportTiming=work.timing});
  } catch(Exception e) { work.result=JsonUtility.ToJson(new Reply{id=work.command.id,ok=false,error=e.Message}); }
  finally { exportWorldScale=oldScale;CreatorExportProfiler.Current=null;editorGizmo.SetVisible(true);cameraObject.targetTexture=oldTarget;RenderTexture.active=previous;if(image)Destroy(image);if(downsample)RenderTexture.ReleaseTemporary(downsample);if(rt){rt.Release();Destroy(rt);}CompleteWork(work); }
 }
 void CaptureThumbnail(string target) {
  if(sceneBusy)throw new Exception("Scene is loading");
  editorGizmo.SetVisible(false);var hidden=new List<Renderer>();
  var scene=!string.IsNullOrEmpty(currentSceneId)?SceneManager.GetSceneByPath(scenePaths[currentSceneId]):default;
  if(target=="actor"&&scene.IsValid()&&scene.isLoaded)hidden.AddRange(scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Renderer>(true)));
  if(target=="scene")hidden.AddRange(body.GetComponentsInChildren<Renderer>(true));
  if(target=="actor"&&backgroundPlane)hidden.Add(backgroundPlane.GetComponent<Renderer>());
  foreach(var clone in copies.Values.Where(x=>x))hidden.AddRange(clone.GetComponentsInChildren<Renderer>(true));
  var previousFlags=hidden.Distinct().ToDictionary(r=>r,r=>r.forceRenderingOff);
  var go=new GameObject("Thumbnail Camera"); var cam=go.AddComponent<Camera>(); cam.CopyFrom(cameraObject); CreatorLinearRendering.ConfigureCamera(cam,linearRendering.Settings);cam.enabled=false; cam.targetTexture=null;
  RenderTexture rt=null; Texture2D image=null; var previous=RenderTexture.active;
  try {
   if(target=="scene"&&!string.IsNullOrEmpty(backgroundId))linearRendering?.UpdateBackground(true,arrangementSceneVisible,false);
   foreach(var r in previousFlags.Keys)r.forceRenderingOff=true;
   if(target=="actor") { cam.clearFlags=CameraClearFlags.SolidColor; cam.backgroundColor=new Color(.18f,.2f,.23f,1); cam.fieldOfView=35; cam.transform.position=body.transform.position+new Vector3(0,1,3); cam.transform.LookAt(body.transform.position+new Vector3(0,1,0)); }
   else cam.transform.SetPositionAndRotation(cameraObject.transform.position,cameraObject.transform.rotation);
   rt=new RenderTexture(256,256,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);rt.antiAliasing=linearRendering.Settings.MsaaSamples;cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;image=CreatorLinearRendering.ReadDisplay(rt);File.WriteAllBytes(Path.Combine(output,"thumbnail-"+target+".png"),image.EncodeToPNG());
  } finally { linearRendering?.UpdateBackground(!string.IsNullOrEmpty(backgroundId),arrangementSceneVisible,Separate2DBackground); RenderTexture.active=previous; cam.targetTexture=null; if(image)Destroy(image); if(rt){rt.Release();Destroy(rt);} Destroy(go); foreach(var item in previousFlags)if(item.Key)item.Key.forceRenderingOff=item.Value; editorGizmo.SetVisible(true); }
 }
 Avatar BuildAvatar(GameObject target) {
  var map=new Dictionary<string,string>{{"Hips","Hips"},{"Spine","Spine"},{"Chest","Spine1"},{"UpperChest","Spine2"},{"Neck","Neck"},{"Head","Head"},{"LeftShoulder","LeftShoulder"},{"LeftUpperArm","LeftArm"},{"LeftLowerArm","LeftForeArm"},{"LeftHand","LeftHand"},{"RightShoulder","RightShoulder"},{"RightUpperArm","RightArm"},{"RightLowerArm","RightForeArm"},{"RightHand","RightHand"},{"LeftUpperLeg","LeftUpLeg"},{"LeftLowerLeg","LeftLeg"},{"LeftFoot","LeftFoot"},{"LeftToes","LeftToeBase"},{"RightUpperLeg","RightUpLeg"},{"RightLowerLeg","RightLeg"},{"RightFoot","RightFoot"},{"RightToes","RightToeBase"}};
  foreach(var side in new[]{"Left","Right"})foreach(var finger in new[]{"Thumb","Index","Middle","Ring","Little"})for(int i=1;i<=3;i++)map[$"{side} {finger} {(i==1?"Proximal":i==2?"Intermediate":"Distal")}"]=$"{side}Hand{(finger=="Little"?"Pinky":finger)}{i}";
  var bones=target.GetComponentsInChildren<Transform>(true); return AvatarBuilder.BuildHumanAvatar(target,new HumanDescription {human=map.Where(p=>bones.Any(x=>x.name==p.Value)).Select(p=>new HumanBone{humanName=p.Key,boneName=p.Value,limit=new HumanLimit{useDefaultValues=true}}).ToArray(),skeleton=bones.Select(x=>new SkeletonBone{name=x.name,position=x.localPosition,rotation=x.localRotation,scale=x.localScale}).ToArray(),armStretch=.05f,legStretch=.05f,upperArmTwist=.5f,lowerArmTwist=.5f,upperLegTwist=.5f,lowerLegTwist=.5f});
 }
 AnimationClipPlayable CreateMotionPlayable(PlayableGraph targetGraph,AnimationClip targetClip) {
  return AnimationClipPlayable.Create(targetGraph,targetClip);
 }
 string MotionChoice(bool active,string action,string idle) {
  if(active&&!string.IsNullOrEmpty(action))return action;
  if(!string.IsNullOrEmpty(idle))return idle;
  return motionClips.ContainsKey("idle")?"idle":"shy";
 }
 float MotionPosition(bool active,float actionTime,float idleTime,AnimationClip targetClip) {
  if(active)return Mathf.Clamp(actionTime,0,Mathf.Max(0,targetClip.length-.0001f));
  return targetClip.length>0?Mathf.Repeat(idleTime,targetClip.length):0;
 }
 void SetupMotion(string path) {
  var b=AssetBundle.LoadFromFile(path); if(!b)throw new Exception("Cannot load motion bundle"); bundles.Add(b); clip=b.GetAllAssetNames().Select(n=>b.LoadAsset<AnimationClip>(n)).FirstOrDefault(c=>c&&c.name.EndsWith("_b")); if(!clip)throw new Exception("Body motion missing");motionClips["shy"]=clip;
  var animator=body.GetComponent<Animator>()??body.AddComponent<Animator>(); animator.avatar=BuildAvatar(body); animator.cullingMode=AnimatorCullingMode.AlwaysAnimate; if(!animator.avatar||!animator.avatar.isValid||!animator.avatar.isHuman)throw new Exception("Invalid motion avatar");
  graph=PlayableGraph.Create("Creator motion"); graph.SetTimeUpdateMode(DirectorUpdateMode.Manual); motion=CreateMotionPlayable(graph,clip);mainMotions["shy"]=motion;mainOutput=AnimationPlayableOutput.Create(graph,"motion",animator);mainOutput.SetSourcePlayable(motion);mainMixer=AnimationMixerPlayable.Create(graph,2);mainLayers=new CreatorAnimationLayers(graph); graph.Play();
 }
 void LoadMotion(string id,string path) {
  var b=AssetBundle.LoadFromFile(path);if(!b)throw new Exception("Cannot load motion "+id);bundles.Add(b);
  var c=b.GetAllAssetNames().Select(n=>b.LoadAsset<AnimationClip>(n)).FirstOrDefault(x=>x&&x.name.EndsWith("_b"));if(!c)throw new Exception("Body motion missing: "+id);
  motionClips[id]=c;mainMotions[id]=CreateMotionPlayable(graph,c);
 }
 void EnsureMotion(string id) {
  if(motionClips.ContainsKey(id))return;
  if(!filmMotions.TryGetValue(id,out var entry))throw new Exception("Motion unavailable: "+id);
  if(!filmMotionBundles.TryGetValue(entry.file,out var bundle)){bundle=AssetBundle.LoadFromFile(entry.file);if(!bundle)throw new Exception("Cannot load motion bundle: "+id);bundles.Add(bundle);filmMotionBundles.Add(entry.file,bundle);}
  var found=bundle.GetAllAssetNames().Select(n=>bundle.LoadAsset<AnimationClip>(n)).Where(c=>c&&c.name==entry.clip).ToArray();
  if(found.Length!=1)throw new Exception("Motion clip unavailable or ambiguous: "+id);
  motionClips.Add(id,found[0]);mainMotions.Add(id,CreateMotionPlayable(graph,found[0]));
 }
 void SampleBlended(PlayableGraph g,AnimationPlayableOutput output,AnimationMixerPlayable mixer,AnimationClipPlayable current,float currentTime,AnimationClipPlayable previous,float previousTime,float previousWeight){
  if(mixer.GetInput(0).IsValid())g.Disconnect(mixer,0);if(mixer.GetInput(1).IsValid())g.Disconnect(mixer,1);
  g.Connect(current,0,mixer,0);g.Connect(previous,0,mixer,1);mixer.SetInputWeight(0,1-previousWeight);mixer.SetInputWeight(1,previousWeight);current.SetTime(currentTime);previous.SetTime(previousTime);output.SetSourcePlayable(mixer);
 }
 // An inactive mixer must release its inputs. Reusing a humanoid playable while
 // it is still connected makes the next graph connection fail, leaving the
 // Humanoid pose without its body translation despite a fixed outer Transform.
 static void ClearBlend(PlayableGraph g,AnimationMixerPlayable mixer){for(int i=0;i<mixer.GetInputCount();i++)if(mixer.GetInput(i).IsValid())g.Disconnect(mixer,i);}
 static bool ValidBlend(bool active,string id,float t,float weight)=>!active||(!string.IsNullOrEmpty(id)&&id.Length<=180&&!float.IsNaN(t)&&!float.IsInfinity(t)&&t>=0&&t<=3600&&!float.IsNaN(weight)&&!float.IsInfinity(weight)&&weight>=0&&weight<=1);
 AnimationClip ResolveLayerClip(string id){EnsureMotion(id);return motionClips[id];}
 bool IsNativeAdditive(string id)=>filmMotions.TryGetValue(id,out var entry)&&entry.isAdditive;
 static ActorPhysicsPlayback.Clock? TimelineTime(Command c) {
  int rate=c.physicsFrameRate;
  if(rate==24 || rate==25 || rate==30 || rate==60){
   if(c.physicsFrame>=0 && c.physicsFrame<=3600*rate)return ActorPhysicsPlayback.Clock.FromFrame(c.physicsFrame,rate);
  }
  if(c.composition!=null && c.composition.version==1)return (ActorPhysicsPlayback.Clock)c.composition.time;
  if(c.postEffects!=null && (c.postEffects.serial || rate>0))return (ActorPhysicsPlayback.Clock)c.postEffects.time;
  return null;
 }
 void Sample(float t,CreatorMotionLayer[] layers) {t=Mathf.Clamp(t,0,clip.length);mainLayers.DetachBase();if(mainBlendActive)SampleBlended(graph,mainOutput,mainMixer,motion,t,mainMotions[mainBlendId],mainBlendTime,mainBlendWeight);else{ClearBlend(graph,mainMixer);mainOutput.SetSourcePlayable(motion);motion.SetTime(t);}mainLayers.Evaluate(mainOutput,mainBlendActive?(Playable)mainMixer:(Playable)motion,layers,ResolveLayerClip,IsNativeAdditive); }
 void SetMainBlend(float time,float weight){mainBlendTime=time;mainBlendWeight=weight;}
 void ApplyMotion(Command c,ActorPhysicsMode mode) {
  CreatorAnimationLayers.Validate(c.motionLayers);
  if(!graph.IsValid()) { if(c.motionActive||c.physicsEnabled) throw new Exception("Local motion or physics resources unavailable"); return; }
  var motionId=MotionChoice(c.motionActive,c.motionId,c.idleMotionId);
  EnsureMotion(motionId);
  if(selectedMotion!=motionId) { selectedMotion=motionId;clip=motionClips[motionId];motion=mainMotions[motionId];mainOutput.SetSourcePlayable(motion); }
  mainBlendActive=(!c.physicsEnabled || mode==ActorPhysicsMode.Hybrid)&&c.blendActive&&!c.motionActive&&c.blendMotionId!=motionId;if(mainBlendActive){EnsureMotion(c.blendMotionId);mainBlendId=c.blendMotionId;mainBlendTime=c.blendMotionTime;mainBlendWeight=c.blendWeight;}
  float target=MotionPosition(c.motionActive,c.motionTime,c.idleMotionTime,clip);
  if(cloth)cloth.skirtMaxAngle=testSkirtAngle>=0?testSkirtAngle:(!c.motionActive && !mainBlendActive && clip.name==QuietIdle?2f:-1f);
  if(c.physicsEnabled && !cloth)throw new Exception("Local cloth metadata unavailable");
  var clock=TimelineTime(c) ?? ActorPhysicsPlayback.Clock.FromLegacyTime(c.idleMotionTime>0?c.idleMotionTime:c.motionTime);
  var blendPose=mainBlendActive?new ActorPhysicsPlayback.BlendPose{motion=mainBlendId,time=mainBlendTime,weight=mainBlendWeight}:default;
  var mainPose=c.actorInstances?.FirstOrDefault(a=>a.id=="ttmr"&&string.IsNullOrEmpty(a.costumeId));
  var gaze=PrepareGaze("ttmr",body,mainPose,"ttmr");
  void SamplePose(float t,CreatorMotionLayer[] layers){gaze?.Restore();Sample(t,layers);gaze?.Sample();}
  mainPlayback.Apply(c.physicsEnabled,clock,motionId,target,clip.length,
                     c.motionLayers,body.transform,mainSolvers,SamplePose,c.actorPlacementId,mode,blendPose,mainBlendActive?SetMainBlend:(Action<float,float>)null,gaze);
 }
 Texture2D LoadTexture(string file) { var t=new Texture2D(2,2,TextureFormat.RGBA32,false);if(!t.LoadImage(File.ReadAllBytes(file)))throw new Exception("Cannot load dialogue texture");return t; }
 Texture2D composedDialogue; string composedDialogueKey;
 Texture2D DialoguePanel(int width,int height,float scale) {
  string key=width+":"+height+":"+Mathf.RoundToInt(40*scale);
  if(composedDialogue&&composedDialogueKey==key)return composedDialogue;
  if(composedDialogue)Destroy(composedDialogue);
  composedDialogue=CreatorDialoguePanel.Compose(dialogueBackground,dialogueFrame,width,height,scale);composedDialogueKey=key;return composedDialogue;
 }
 Texture2D NameGradient(int width,int height,float scale) {
  width=Mathf.Clamp(width,1,1920);height=Mathf.Clamp(height,1,1920);string key=width+":"+height+":"+scale+":"+subtitleColor+":"+subtitleColorEnd;
  if(coloredName&&coloredNameKey==key)return coloredName; if(coloredName)Destroy(coloredName);
  Color a,b;if(!ColorUtility.TryParseHtmlString(subtitleColor,out a))a=new Color(.34f,.34f,.42f);if(!ColorUtility.TryParseHtmlString(subtitleColorEnd,out b))b=a;
  Color32[] src=dialogueName.GetPixels32(),pixels=new Color32[width*height];int left=Mathf.Min(Mathf.RoundToInt(33*scale),width/2),right=Mathf.Min(Mathf.RoundToInt(33*scale),width/2);
  for(int y=0;y<height;y++)for(int x=0;x<width;x++){int sx=x<left&&left>0?x*33/left:x>=width-right&&right>0?33+(x-(width-right))*33/right:32;int sy=Mathf.Min(dialogueName.height-1,y*dialogueName.height/height);Color32 p=src[sy*dialogueName.width+Mathf.Clamp(sx,0,dialogueName.width-1)];Color tint=Color.Lerp(a,b,width>1?(float)x/(width-1):0);pixels[y*width+x]=new Color32((byte)(p.r*tint.r),(byte)(p.g*tint.g),(byte)(p.b*tint.b),p.a);}
  coloredName=new Texture2D(width,height,TextureFormat.RGBA32,false);coloredName.SetPixels32(pixels);coloredName.Apply();coloredNameKey=key;return coloredName;
 }
 Texture CompositionMedia(string id,CreatorEffectLayer[] effects,int w,int h){var image=screenMedia.RenderItem(id,w,h);return storyEffects.ApplyLayers(storyEffects.Apply(image,"media",w,h),effects,w,h);}
 RenderTexture RenderWorldLayer(int w,int h,Renderer[] actors,int scale=1){
  linearRendering?.SyncKeyLight();
  Texture fixedBg=!string.IsNullOrEmpty(backgroundId)&&arrangementSceneVisible&&cameraObject.cullingMask!=0?backgroundTexture:null;
  if(!fixedBg)return storyEffects.World(cameraObject,w,h,actors,FitBackground,scale);
  suppressBackgroundPlane=true;
  try{return storyEffects.World(cameraObject,w,h,actors,FitBackground,scale,fixedBg);}
  finally{suppressBackgroundPlane=false;FitBackground();}
 }
 RenderTexture RenderComposition(int w,int h,bool preview){
  using(CreatorExportProfiler.Measure("compositionMs")){
   var output=storyEffects.Blank(w,h);
   var actors=body.GetComponentsInChildren<Renderer>(true).Concat(copies.Values.Where(x=>x).SelectMany(x=>x.GetComponentsInChildren<Renderer>(true))).ToArray();
   foreach(var n in composition.nodes){Texture layer=null;
    if(n.kind=="world"){if(preview)layer=shotFrames.Read(previewShot);if(!layer)using(CreatorExportProfiler.Measure("compositionWorldMs"))layer=RenderWorldLayer(w,h,actors,exportWorldScale);}
    else if(n.kind=="media"){using(CreatorExportProfiler.Measure("compositionMediaMs"))layer=CompositionMedia(n.id,n.effects,w,h);}
    else if(n.kind=="effect"){using(CreatorExportProfiler.Measure("compositionEffectMs")){output=storyEffects.Copy(storyEffects.ApplyLayers(output,n.effects,w,h),w,h);}continue;}
    else if(n.kind=="transition"){using(CreatorExportProfiler.Measure("compositionTransitionMs")){var left=storyEffects.Copy(storyEffects.TransformLayer(storyEffects.Mask(CompositionMedia(n.leftId,n.leftEffects,w,h),n.leftMasks,LayerQuad(n.leftId),w,h),n.leftLayout,w,h),w,h);var right=storyEffects.TransformLayer(storyEffects.Mask(CompositionMedia(n.rightId,n.rightEffects,w,h),n.rightMasks,LayerQuad(n.rightId),w,h),n.rightLayout,w,h);layer=storyEffects.Transition(left,right,n.transition,n.progress,w,h);}}
    else if(n.kind=="codeUI"){layer=storyEffects.ApplyLayers(storyEffects.Apply(codeImages[n.id],"transition",w,h),n.effects,w,h);}
    else if(n.kind=="ui"){using(CreatorExportProfiler.Measure("compositionUiMs")){uiGraph.Set(n.draws);layer=storyEffects.ApplyLayers(storyEffects.Apply(uiGraph.Render(w,h),"transition",w,h),n.effects,w,h);}}
    else if(n.kind=="dialogue"){
     using(CreatorExportProfiler.Measure("compositionDialogueMs")){
      Texture panel=null,name=null;var oldColor=subtitleColor;var oldEnd=subtitleColorEnd;
      try{subtitleColor=n.color;subtitleColorEnd=n.colorEnd;if(n.style=="game"&&dialogueBackground&&dialogueFrame&&dialogueName){float scale=h*.25f/dialogueBackground.height;panel=DialoguePanel(Mathf.RoundToInt(w*.84f),Mathf.RoundToInt(h*.25f),scale);name=NameGradient(Mathf.RoundToInt(w*.84f*.44f),Mathf.RoundToInt(h*.07f),Mathf.RoundToInt(h*.07f)/(float)dialogueName.height);}
       layer=storyEffects.ApplyLayers(storyEffects.Apply(storyDialogue.Render(w,h,n.speaker,n.text,n.style,panel,name,n.x,n.y,n.scale,n.opacity,n.nameTextColor,n.subtitleFont,n.runs),"dialogue",w,h),n.effects,w,h);
      }finally{subtitleColor=oldColor;subtitleColorEnd=oldEnd;}
     }
    }
    using(CreatorExportProfiler.Measure("compositionCompositeMs"))storyEffects.Composite(output,storyEffects.TransformLayer(storyEffects.Mask(layer,n.masks,LayerQuad(n.id),w,h),n.layout,w,h));
   }
   return output;
  }
 }
 RenderTexture RenderStory(int width,int height)=>RenderStoryFrame(width,height,false);
 RenderTexture RenderStoryFrame(int width,int height,bool preview){
  // Blit changes the active target. Restore the caller's target before IMGUI
  // presents the returned texture (or draws an error), including early returns.
  var previous=RenderTexture.active;var previousSrgb=GL.sRGBWrite;
  try{return RenderStoryContents(width,height,preview);}
  finally{RenderTexture.active=previous;GL.sRGBWrite=previousSrgb;}
 }
 RenderTexture RenderStoryContents(int width,int height,bool preview){
  if(composition!=null)return RenderComposition(width,height,preview);
  var actors=body.GetComponentsInChildren<Renderer>(true).Concat(copies.Values.Where(x=>x).SelectMany(x=>x.GetComponentsInChildren<Renderer>(true))).Distinct().ToArray();
  var output=RenderWorldLayer(width,height,actors,exportWorldScale);
  using(CreatorExportProfiler.Measure("storyMediaMs"))storyEffects.Overlay(output,screenMedia.Render(width,height),"media");
  float scale=Mathf.Min(width/960f,height/540f);Texture panel=null,name=null;
  if(subtitleStyle=="game"&&dialogueBackground&&dialogueFrame&&dialogueName){panel=DialoguePanel(Mathf.RoundToInt(width*.84f),Mathf.RoundToInt(height*.25f),scale);name=NameGradient(Mathf.RoundToInt(width*.84f*.44f),Mathf.RoundToInt(height*.07f),Mathf.RoundToInt(height*.07f)/(float)dialogueName.height);}
  using(CreatorExportProfiler.Measure("storyDialogueMs"))storyEffects.Overlay(output,storyDialogue.Render(width,height,subtitleSpeaker,subtitleText,subtitleStyle,panel,name,nameTextColor:subtitleNameTextColor,subtitleFont:subtitleFontId,runs:subtitleRuns),"dialogue");
  using(CreatorExportProfiler.Measure("storyUiMs"))storyEffects.Overlay(output,uiGraph.Render(width,height),"transition");return output;
 }
 void OnGUI(){bool measure=CreatorExportProfiler.PreviewEnabled&&Event.current.type==EventType.Repaint;long start=measure?CreatorExportProfiler.Stamp():0;try{DrawPreviewGUI();}finally{if(measure){CreatorExportProfiler.PreviewCount++;CreatorExportProfiler.PreviewMs+=CreatorExportProfiler.Elapsed(start);}}}
 void DrawPreviewGUI() {if(shotWorker)return;if(gpuVideoExport!=null){GUI.Label(new Rect(12,12,Screen.width-24,32),"正在 GPU 导出视频，预览已暂停以加速渲染…");return;}if(storyEffects!=null&&(composition!=null||storyEffects.Enabled)&&cameraObject&&body){if(Event.current.type==EventType.Repaint){try{storyEffects.Clear();var storyFrame=RenderStoryFrame(Screen.width,Screen.height,true);storyError=null;GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),storyFrame,ScaleMode.StretchToFill,false);}catch(Exception e){if(storyError!=e.Message)Debug.LogException(e);storyError=e.Message;GUI.Label(new Rect(12,12,Screen.width-24,80),"画面效果预览失败："+e.Message);}}}else{screenMedia?.Draw();DrawDialogue();CreatorUIOverlay.Draw(uiRects);uiGraph?.Draw();}if(!maskHandles.Draw())screenMedia?.Handles(); }
 void DrawDialogue() {
  if(string.IsNullOrEmpty(subtitleText))return;
  if(subtitleRuns!=null&&storyDialogue!=null){
   if(Event.current.type==EventType.Repaint){var w=Screen.width;var h=Screen.height;Texture panel=null,name=null;
    if(subtitleStyle=="game"&&dialogueBackground&&dialogueFrame&&dialogueName){float scale=Mathf.Min(w/960f,h/540f);panel=DialoguePanel(Mathf.RoundToInt(w*.84f),Mathf.RoundToInt(h*.25f),scale);name=NameGradient(Mathf.RoundToInt(w*.84f*.44f),Mathf.RoundToInt(h*.07f),Mathf.RoundToInt(h*.07f)/(float)dialogueName.height);}
    var layer=storyDialogue.Render(w,h,subtitleSpeaker,subtitleText,subtitleStyle,panel,name,nameTextColor:subtitleNameTextColor,subtitleFont:subtitleFontId,runs:subtitleRuns);GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),layer);}
   return;
  }
  var subtitleFont=guiFonts.Get(subtitleFontId);
  if(subtitleStyle=="game"&&dialogueBackground&&dialogueFrame&&dialogueName) {
   float scale=Mathf.Min(Screen.width/960f,Screen.height/540f),x=Screen.width*.08f,w=Screen.width*.84f,y=Screen.height*.70f,h=Screen.height*.25f;
   var gameBox=new Rect(x,y,w,h);var nameBox=new Rect(x,y-Screen.height*.065f,w*.44f,Screen.height*.07f);GUI.DrawTexture(gameBox,DialoguePanel(Mathf.RoundToInt(w),Mathf.RoundToInt(h),scale),ScaleMode.StretchToFill,true);GUI.DrawTexture(nameBox,NameGradient(Mathf.RoundToInt(nameBox.width),Mathf.RoundToInt(nameBox.height),Mathf.RoundToInt(nameBox.height)/(float)dialogueName.height));
   var label=new GUIStyle(GUI.skin.label){font=subtitleFont,fontSize=Mathf.Clamp((int)(Screen.height*.045f),14,56),wordWrap=true};label.normal.textColor=new Color(.2f,.2f,.2f);var nameLabel=new GUIStyle(label){fontStyle=FontStyle.Bold};nameLabel.normal.textColor=ColorUtility.TryParseHtmlString(subtitleNameTextColor,out var nameInk)?nameInk:Color.white;
   GUI.Label(new Rect(nameBox.x+Screen.width*.025f,nameBox.y,nameBox.width-Screen.width*.05f,nameBox.height),subtitleSpeaker,nameLabel);GUI.Label(new Rect(gameBox.x+Screen.width*.04f,gameBox.y+Screen.height*.025f,gameBox.width-Screen.width*.08f,gameBox.height-Screen.height*.04f),subtitleText,label);return;
  }
  float margin=Screen.width*.09f, height=Mathf.Clamp(Screen.height*.22f,70,200);var box=new Rect(margin,Screen.height-height-Screen.height*.06f,Screen.width-margin*2,height);
  if(subtitleStyle!="subtitle")GUI.Box(box,GUIContent.none);var title=new GUIStyle(GUI.skin.label){font=subtitleFont,fontSize=Mathf.Clamp((int)(Screen.height*.032f),14,30),fontStyle=FontStyle.Bold,wordWrap=true};
  var text=new GUIStyle(title){fontStyle=FontStyle.Normal,fontSize=Mathf.Clamp((int)(Screen.height*.033f),14,30)};
  var titleRect=new Rect(box.x+12,box.y+6,box.width-24,box.height*.3f);var textRect=new Rect(box.x+12,box.y+box.height*.3f,box.width-24,box.height*.65f);
  if(subtitleStyle=="subtitle") { var shadowTitle=new GUIStyle(title);shadowTitle.normal.textColor=Color.black;var shadowText=new GUIStyle(text);shadowText.normal.textColor=Color.black;foreach(var offset in new[]{new Vector2(-1,0),new Vector2(1,0),new Vector2(0,-1),new Vector2(0,1)}) { GUI.Label(new Rect(titleRect.position+offset,titleRect.size),subtitleSpeaker,shadowTitle);GUI.Label(new Rect(textRect.position+offset,textRect.size),subtitleText,shadowText); } }
  GUI.Label(titleRect,subtitleSpeaker,title);GUI.Label(textRect,subtitleText,text);
 }
 void OnDestroy() {shotFrames?.Dispose();RestoreGpuPacing();if(gpuVideoExport!=null){gpuVideoExport.Fault("Player stopped during GPU export");try{gpuVideoExport.Dispose();}catch(Exception e){Debug.LogException(e);}gpuVideoExport=null;}storyEffects?.Dispose();storyDialogue?.Dispose();guiFonts.Dispose();screenMedia?.Dispose();linearRendering?.Dispose();uiGraph?.Dispose();mainLayers?.Dispose();foreach(var layers in copyLayers.Values)layers.Dispose(); if(composedDialogue)Destroy(composedDialogue);if(coloredName)Destroy(coloredName); foreach(var a in copyAvatars.Values)if(a)Destroy(a);foreach(var f in faceInstances.Values){if(f.mesh)Destroy(f.mesh);if(f.decalMesh)Destroy(f.decalMesh);if(f.eyeMaterial)Destroy(f.eyeMaterial);}foreach(var g in copyGraphs.Values)if(g.IsValid())g.Destroy();if(graph.IsValid())graph.Destroy(); running=false; listener?.Stop(); foreach(var bundle in bundles) if(bundle) bundle.Unload(true); }
}

