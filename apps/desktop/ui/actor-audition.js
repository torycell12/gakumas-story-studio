// A live Player preview with its own clock. Project clips are edited only by the picker's Apply action.
globalThis.CreatorActorAudition = function(e) {
  let session = null, revision = 0;
  const now = () => globalThis.performance.now();

  function close(resume = true) {
    if (!session) return;
    const old = session;
    session = null;
    revision++;
    cancelAnimationFrame(old.raf);
    document.removeEventListener('keydown',escape,true);
    old.panel.remove();
    if (resume && old.resume && old.project === e.state() && old.time === e.state().current) e.play(true);
    e.restore();
  }
  function valid(s) {
    const p = e.state();
    return s.project === p && p.current === s.time && p.selectedClip === s.selected &&
      p.tracks.includes(s.track) && s.track.clips.includes(s.clip) && p.objects.includes(s.actor);
  }
  function escape(event) {
    if(event.key!=='Escape' || event.isComposing)return;
    event.preventDefault();
    event.stopPropagation();
    close();
  }
  function open(track, clip) {
    close(false);
    const project = e.state(), actor = project.objects.find(o => o.id === track.target);
    if (!actor) throw Error('片段所属角色不可用');
    const panel = document.createElement('section');
    panel.className = 'actor-source-picker modal';
    panel.setAttribute('aria-label', track.type === 'animation' ? '动画试演' : '表情试演');
    const s = {project, actor, track, clip, selected:project.selectedClip, time:project.current,
      resume:e.playing(), panel, frame:-1, asset:null};
    session = s;
    e.play(false);
    document.addEventListener('keydown',escape,true);
    panel.onkeydown = event => event.stopPropagation();
    const inspector = document.querySelector('.right-panel'), preview = document.querySelector('.creator-preview-panel');
    // When the two tabs share a dock, keep both the picker and the Player on the preview tab.
    const sharedDock = preview && (inspector.closest('.dock-group') === preview.closest('.dock-group') || inspector.closest('.dock-floating'));
    if (preview?.classList.contains('hidden')) window.CreatorPanelLayout.activate('preview');
    (sharedDock ? preview : inspector).append(panel);
    function advance(stamp) {
      if(session!==s)return;
      tick(stamp);
      if(session===s)s.raf=requestAnimationFrame(advance);
    }
    s.raf=requestAnimationFrame(advance);
    return {
      show(html) { panel.innerHTML = html; panel.querySelector('[data-close]').onclick = () => close(); },
      close() { if (session === s) close(); },
      async select(asset) {
        const request = ++revision;
        e.clearPending();
        s.asset = null;
        s.frame = -1;
        const motion = e.motion(asset.id), face = e.face(asset.id), shape = e.shape(asset.id);
        if (face && !face.channels) await e.prepare(actor, asset.id, 0);
        if (session !== s || revision !== request || !valid(s)) return;
        const channels = face?.channels.filter(c => e.supports(actor,c.shape));
        if (face && !channels.length || shape && !e.supports(actor,shape.source)) throw Error('此角色没有可用的表情通道');
        if (!motion && !face && !shape) throw Error('试演素材不可用');
        s.asset = {motion, face, channels, shape};
        s.started = null;
        s.frame = -1;
        tick(now());
      }
    };
  }
  function tick(stamp) {
    const s = session;
    if (!s) return;
    if (!valid(s)) { close(false); return; }
    if (!s.asset || e.busy()) return;
    s.started ??= stamp;
    const {motion, face, channels, shape} = s.asset, rate = 30;
    const animated = motion && !motion.isPose || face && face.length > 1 / rate || shape?.source.startsWith('eyeMaterial.');
    const frame = animated ? Math.floor(Math.max(0,stamp-s.started)*rate/1000) % (3600*rate) : 0;
    if (frame === s.frame) return;
    const time = frame / rate;
    const local = motion ? CreatorAnimationLayers.motionTime(motion,time,true) : face ? (animated ? time % face.length : 0) : time;
    const body = {motionActive:!!motion && !motion.isAdditive, motionId:motion?.motionId || '', motionTime:local,
      idleMotionId:e.idle(), idleMotionTime:0, motionLayers:[], blendActive:false};
    if (motion?.isAdditive) body.motionLayers.push({id:'audition',motionId:motion.motionId,time:local,
      weight:1,additive:true,scope:motion.defaultScope || 'full'});
    const faceShapes = face ? channels.map(c=>({name:c.shape,weight:Math.max(0,Math.min(1,CreatorAnimationLayers.sample(c.keys,local)/100))})) :
      shape ? [{name:shape.source,weight:1,...(shape.source.startsWith('eyeMaterial.')?{time}:{})}] : [];
    const origin = [0,0,0], scale = [1,1,1], placement = 'audition-'+revision;
    const actor = {id:s.actor.id,characterId:e.character(s.actor),costumeId:e.costume(s.actor),visible:true,
      position:origin,rotation:origin,scale,placementId:placement,faceWeight:0,faceShapes,...body};
    const actors = [actor];
    if(actor.id!=='ttmr')actors.push({id:'ttmr',characterId:'ttmr',visible:false,position:origin,rotation:origin,scale});
    const fullBody = s.track.type === 'animation';
    const packet = {kind:'state',...e.settings(),hasArrangement:true,cameraEnabled:true,sceneVisible:false,sceneId:'',
      cameraPosition:fullBody?[0,.85,3.55]:[0,1.46,1.12],cameraRotation:[0,180,0],fov:fullBody?35:30,
      actorPosition:origin,actorRotation:origin,actorScale:scale,actorPlacementId:placement,actorInstances:actors,...body,
      physicsFrame:frame,physicsFrameRate:rate,postEffects:{enabled:false,serial:true,time,targets:[]},
      composition:{version:1,time,nodes:[{kind:'world',id:'world'}]}};
    s.frame = frame;
    e.send(packet);
  }
  return {open,close,tick,get active(){return !!session;},get revision(){return revision;}};
};
