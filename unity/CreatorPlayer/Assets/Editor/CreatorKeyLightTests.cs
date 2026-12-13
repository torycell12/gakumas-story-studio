using System;
using UnityEngine;

// Batch-mode checks for time-varying key light segments and JsonUtility compatibility.
public static class CreatorKeyLightTests {
 public static void Run(){
  int checks=0;
  Action<bool,string> check=(ok,message)=>{if(!ok)throw new Exception("KeyLight check: "+message);checks++;};
  Action<Vector3,Vector3,string> near=(a,b,message)=>{check((a-b).magnitude<1e-4f,message+" got "+a+" expected "+b);};
  var cam=new GameObject("KeyLight test camera");
  try{
   cam.transform.rotation=Quaternion.Euler(0,90,0);
   var fallback=new Vector3(0.2f,0.8f,0.5f);

   // 1. Legacy single-value keyLight JSON round-trip.
   var legacy=JsonUtility.FromJson<CreatorRenderSettings>("{\"keyLight\":{\"direction\":[0.1,0.9,0.3],\"followCamera\":true}}");
   legacy.Validate();
   near(CreatorLinearRendering.EvaluateKeyLight(legacy,fallback,cam.transform,0),cam.transform.rotation*new Vector3(0.1f,0.9f,0.3f),"legacy followCamera at t=0");
   near(CreatorLinearRendering.EvaluateKeyLight(legacy,fallback,cam.transform,99),cam.transform.rotation*new Vector3(0.1f,0.9f,0.3f),"legacy followCamera at t=99");

   // 2. Segmented timeline JSON (including unsorted order, omitted direction in JsonUtility, and smooth transition).
   var json="{\"keyLight\":{\"direction\":[0.2,0.8,0.5],\"followCamera\":false,\"segments\":["
    +"{\"from\":10,\"direction\":[-0.4,0.7,0.5],\"followCamera\":true,\"transition\":2},"
    +"{\"from\":4,\"followCamera\":true},"
    +"{\"from\":20,\"direction\":[0,1,0],\"followCamera\":false,\"transition\":0}"
    +"]}}";
   var parsed=JsonUtility.FromJson<CreatorRenderSettings>(json);
   parsed.Validate();
   var sorted=CreatorLinearRendering.SortKeyLightSegments(parsed.keyLight.segments);
   check(sorted!=null&&sorted.Length==3&&sorted[0].from==4&&sorted[1].from==10&&sorted[2].from==20,"sorted segments");

   // Before first segment -> top-level world-space base
   near(CreatorLinearRendering.EvaluateKeyLight(parsed,fallback,cam.transform,1.5,sorted),new Vector3(0.2f,0.8f,0.5f),"before first segment");
   // Segment at t=4 inherits previous direction [0.2,0.8,0.5] and turns followCamera on
   near(CreatorLinearRendering.EvaluateKeyLight(parsed,fallback,cam.transform,6.0,sorted),cam.transform.rotation*new Vector3(0.2f,0.8f,0.5f),"inherited direction with followCamera=true");
   // Mid-transition at t=11 (u=0.5 between rotated [0.2,0.8,0.5] and rotated [-0.4,0.7,0.5])
   var mid=CreatorLinearRendering.EvaluateKeyLight(parsed,fallback,cam.transform,11.0,sorted);
   var a=cam.transform.rotation*new Vector3(0.2f,0.8f,0.5f);
   var b=cam.transform.rotation*new Vector3(-0.4f,0.7f,0.5f);
   check(Vector3.Angle(mid,a)>1f&&Vector3.Angle(mid,b)>1f,"smooth transition midway between start and target");
   // Settled segment at t=12 -> target [-0.4,0.7,0.5] * rotation
   near(CreatorLinearRendering.EvaluateKeyLight(parsed,fallback,cam.transform,12.5,sorted),b,"settled transitioned segment");
   // Hard cut at t=20 -> world [0,1,0]
   near(CreatorLinearRendering.EvaluateKeyLight(parsed,fallback,cam.transform,20.0,sorted),new Vector3(0f,1f,0f),"hard cut to world vector");
   // Seeking backwards still evaluates earlier segment deterministically
   near(CreatorLinearRendering.EvaluateKeyLight(parsed,fallback,cam.transform,1.0,sorted),new Vector3(0.2f,0.8f,0.5f),"seek backwards determinism");

   // 3. Invalid segments rejected
   foreach(var bad in new[]{
    "{\"keyLight\":{\"direction\":[0,0,0]}}",
    "{\"keyLight\":{\"segments\":[{\"from\":-1,\"direction\":[0,1,0]}]}}",
    "{\"keyLight\":{\"segments\":[{\"from\":2,\"direction\":[1,0]}]}}",
    "{\"keyLight\":{\"segments\":[{\"from\":2,\"direction\":[0,0,0]}]}}",
    "{\"keyLight\":{\"segments\":[{\"from\":2,\"transition\":-0.5,\"direction\":[0,1,0]}]}}"
   }){
    bool threw=false;
    try{JsonUtility.FromJson<CreatorRenderSettings>(bad).Validate();}catch(Exception){threw=true;}
    check(threw,"rejected invalid keyLight: "+bad);
   }
  }finally{UnityEngine.Object.DestroyImmediate(cam);}
  Debug.Log("KeyLight checks passed: "+checks);
 }
}
