using System;
using System.Collections.Generic;
using UnityEngine;

// The ASS exporter ships copies of the same original font files.
public sealed class CreatorSubtitleFonts : IDisposable {
 readonly Dictionary<string,Font> loaded=new Dictionary<string,Font>();
 static readonly Dictionary<string,string> files=new Dictionary<string,string> {
  {"noto-sans","NotoSansCJKsc-Regular"},{"noto-serif","NotoSerifCJKsc-Regular"},{"wenkai","LXGWWenKai-Regular"}
 };
 public static bool Valid(string id)=>string.IsNullOrEmpty(id)||id=="default"||files.ContainsKey(id);
 public Font Get(string id){
  if(string.IsNullOrEmpty(id))id="default";
  if(loaded.TryGetValue(id,out var font))return font;
  if(id=="default")font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",24);
  else{
   if(!files.TryGetValue(id,out var file))throw new ArgumentException("Unknown subtitle font");
   font=Resources.Load<Font>("DialogueFonts/"+file);
   if(!font)throw new InvalidOperationException("Missing subtitle font: "+file);
  }
  loaded.Add(id,font);return font;
 }
 public void Dispose(){if(loaded.TryGetValue("default",out var font)&&font)UnityEngine.Object.Destroy(font);loaded.Clear();}
}

[Serializable] public sealed class CreatorSubtitleRun {
 public string text,font,color;public int size;
 public static void Validate(CreatorSubtitleRun[] runs,string visible){
  if(runs==null)return;
  if(runs.Length>500||visible==null)throw new ArgumentException("Invalid subtitle runs");
  var full=new System.Text.StringBuilder();
  foreach(var r in runs){
   if(r==null||string.IsNullOrEmpty(r.text)||full.Length+r.text.Length>500||!CreatorSubtitleFonts.Valid(r.font)||r.size<50||r.size>200||(!string.IsNullOrEmpty(r.color)&&(r.color.Length!=7||r.color[0]!='#'||!ColorUtility.TryParseHtmlString(r.color,out _))))throw new ArgumentException("Invalid subtitle style");
   full.Append(r.text);
  }
  if(!full.ToString().StartsWith(visible,StringComparison.Ordinal))throw new ArgumentException("Invalid subtitle prefix");
 }
}

// A transparent dialogue layer for the same preview/export compositor.
public sealed class CreatorDialogueLayer:IDisposable {
 readonly CreatorUIGraph graph;readonly CreatorSubtitleFonts fonts=new CreatorSubtitleFonts();Font font;Texture panel,name;string signature;
 public CreatorDialogueLayer(Shader shader){graph=new CreatorUIGraph(shader,null,key=>key.StartsWith("run:")?fonts.Get(key.Substring(4)).material.mainTexture:key=="font"?font.material.mainTexture:key=="panel"?panel:key=="name"?name:Texture2D.whiteTexture,4096);}
 static CreatorUIDraw Quad(string texture,float x,float y,float w,float h,int width,int height,Color color){return new CreatorUIDraw{texture=texture,points=new[]{x/width,1-(y+h)/height,(x+w)/width,1-(y+h)/height,(x+w)/width,1-y/height,x/width,1-y/height},uv=new[]{0f,0f,1f,1f},linearInput=texture=="panel"||texture=="name",color=new[]{color.r,color.g,color.b,color.a}};}
 void Text(List<CreatorUIDraw> list,string text,float x,float y,float width,float height,int size,int w,int h,Color color){float cursor=x,baseline=y+size;foreach(char c in text??""){if(c=='\r')continue;if(c=='\n'){cursor=x;baseline+=size*1.25f;continue;}if(!font.GetCharacterInfo(c,out var g,size))continue;if(cursor+g.advance>x+width){cursor=x;baseline+=size*1.25f;}if(baseline>y+height)break;var q=Quad("font",cursor+g.minX,baseline-g.maxY,g.maxX-g.minX,g.maxY-g.minY,w,h,color);q.alphaOnly=true;q.vertexUV=new[]{g.uvBottomLeft.x,g.uvBottomLeft.y,g.uvBottomRight.x,g.uvBottomRight.y,g.uvTopRight.x,g.uvTopRight.y,g.uvTopLeft.x,g.uvTopLeft.y};list.Add(q);cursor+=g.advance;}}
 struct StyledGlyph {public CharacterInfo glyph;public int index,size;public string key;public Color color;public bool newline;}
 void RichText(List<CreatorUIDraw> list,CreatorSubtitleRun[] runs,int visible,float x,float y,float width,float height,int size,int w,int h,Color ink,bool outline){
  var groups=new Dictionary<(string,int),System.Text.StringBuilder>();
  foreach(var run in runs){var key=(run.font,Mathf.Max(1,Mathf.RoundToInt(size*run.size/100f)));if(!groups.TryGetValue(key,out var chars))groups[key]=chars=new System.Text.StringBuilder();chars.Append(run.text);}
  foreach(var group in groups)fonts.Get(group.Key.Item1).RequestCharactersInTexture(group.Value.ToString(),group.Key.Item2,FontStyle.Normal);
  var glyphs=new List<StyledGlyph>();int index=0;
  foreach(var run in runs){
   var f=fonts.Get(run.font);int px=Mathf.Max(1,Mathf.RoundToInt(size*run.size/100f));Color color=ColorUtility.TryParseHtmlString(run.color??"",out var custom)?custom:ink;
   foreach(char ch in run.text){int i=index++;if(ch=='\r')continue;if(ch=='\n'){glyphs.Add(new StyledGlyph{newline=true,size=px});continue;}if(f.GetCharacterInfo(ch,out var g,px))glyphs.Add(new StyledGlyph{glyph=g,index=i,size=px,key="run:"+run.font,color=color});}
  }
  for(int first=0;first<glyphs.Count;){
   int end=first;float advance=0;int lineSize=size;
   while(end<glyphs.Count&&!glyphs[end].newline){var v=glyphs[end];if(end>first&&advance+v.glyph.advance>width)break;advance+=v.glyph.advance;lineSize=Math.Max(lineSize,v.size);end++;}
   if(height<lineSize)break;float cursor=x,baseline=y+lineSize;
   for(int i=first;i<end;i++){var v=glyphs[i];var g=v.glyph;if(v.index>=visible)return;
    for(int pass=outline?0:4;pass<5;pass++){float dx=pass==0?-1:pass==1?1:0,dy=pass==2?-1:pass==3?1:0;
     var q=Quad(v.key,cursor+g.minX+dx,baseline-g.maxY+dy,g.maxX-g.minX,g.maxY-g.minY,w,h,pass<4?Color.black:v.color);
     q.alphaOnly=true;q.vertexUV=new[]{g.uvBottomLeft.x,g.uvBottomLeft.y,g.uvBottomRight.x,g.uvBottomRight.y,g.uvTopRight.x,g.uvTopRight.y,g.uvTopLeft.x,g.uvTopLeft.y};list.Add(q);
    }cursor+=g.advance;
   }
   first=end<glyphs.Count&&glyphs[end].newline?end+1:end;y+=lineSize*1.25f;height-=lineSize*1.25f;
  }
 }
 public Texture Render(int w,int h,string speaker,string text,string style,Texture boxTexture,Texture nameTexture,float offsetX=0,float offsetY=0,float zoom=1,float opacity=1,string nameTextColor=null,string subtitleFont=null,CreatorSubtitleRun[] runs=null){
  font=fonts.Get(subtitleFont);
  string key=w+"/"+h+"/"+speaker+"/"+text+"/"+style+"/"+(boxTexture?boxTexture.GetInstanceID():0)+"/"+(nameTexture?nameTexture.GetInstanceID():0);
  // Re-request glyphs: a dynamic font atlas may have been rebuilt by IMGUI.
  panel=boxTexture;name=nameTexture;var list=new List<CreatorUIDraw>();
  if(!string.IsNullOrEmpty(text)){
   bool game=style=="game"&&panel&&name;int size=Mathf.Clamp(Mathf.RoundToInt(h*(game?.045f:.033f)),14,56);font.RequestCharactersInTexture((speaker??"")+text,size,FontStyle.Normal);
   float x=w*(game?.08f:.09f),y=h*(game?.70f:.72f),width=w*(game?.84f:.82f),height=h*(game?.25f:.22f);
   Color nameInk=ColorUtility.TryParseHtmlString(nameTextColor,out var parsedInk)?parsedInk:Color.white;
   if(game){list.Add(Quad("panel",x,y,width,height,w,h,Color.white));list.Add(Quad("name",x,y-h*.065f,width*.44f,h*.07f,w,h,Color.white));Text(list,speaker,x+w*.025f,y-h*.06f,width*.40f,h*.065f,size,w,h,nameInk);if(runs==null)Text(list,text,x+w*.04f,y+h*.025f,width-w*.08f,height-h*.04f,size,w,h,new Color(.2f,.2f,.2f));else RichText(list,runs,text.Length,x+w*.04f,y+h*.025f,width-w*.08f,height-h*.04f,size,w,h,new Color(.2f,.2f,.2f),false);}
   else{if(style!="subtitle")list.Add(Quad("",x,y,width,height,w,h,new Color(.08f,.08f,.1f,.85f)));if(style=="subtitle"){foreach(var d in new[]{new Vector2(-1,0),new Vector2(1,0),new Vector2(0,-1),new Vector2(0,1)}){Text(list,speaker,x+12+d.x,y+6+d.y,width-24,height*.3f,size,w,h,Color.black);if(runs==null)Text(list,text,x+12+d.x,y+height*.3f+d.y,width-24,height*.65f,size,w,h,Color.black);}}Text(list,speaker,x+12,y+6,width-24,height*.3f,size,w,h,Color.white);if(runs==null)Text(list,text,x+12,y+height*.3f,width-24,height*.65f,size,w,h,Color.white);else RichText(list,runs,text.Length,x+12,y+height*.3f,width-24,height*.65f,size,w,h,Color.white,style=="subtitle");}
  }
  // Text alpha and metrics use the current atlas; changing it invalidates cache.
  foreach(var d in list){for(int i=0;i<4;i++){d.points[i*2]=(d.points[i*2]-.5f)*zoom+.5f+offsetX;d.points[i*2+1]=(d.points[i*2+1]-.5f)*zoom+.5f+offsetY;}d.color[3]*=opacity;}
  graph.Set(list.ToArray());signature=key;return graph.Render(w,h);
 }
 public void Dispose(){graph.Dispose();fonts.Dispose();}
}

