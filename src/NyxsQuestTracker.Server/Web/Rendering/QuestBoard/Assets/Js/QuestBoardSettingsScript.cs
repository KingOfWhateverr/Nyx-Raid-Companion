namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

internal static class QuestBoardSettingsScript
{
    internal const string Value = """
(function(){
  var btn = document.getElementById('qbRebuild');
  var refresh = document.getElementById('qbRefresh');
  var s = document.getElementById('qbState');
  var st = document.getElementById('qbStarted');
  var c = document.getElementById('qbCompleted');
  var e = document.getElementById('qbError');

  var profSel = document.getElementById('qbProfile');
  var profPrev = document.getElementById('qbProfilePreview');

  var localeSel = document.getElementById('qbLocale');

  async function loadLocaleSettings(){
    if(!localeSel) return;
    try {
      var r = await fetch('/questboard/api/settings/locale', { cache:'no-store', headers: hdr });
      if(!r.ok) return;
      var j = await r.json();
      var available = (j && j.availableLocaleCodes) || [];
      var enabled = (j && j.enabledLocaleCodes) || [];
      var current = (j && j.currentLocaleCode) || 'en';

      while(localeSel.firstChild){ localeSel.removeChild(localeSel.firstChild); }

      // Normalize enabled set for lookups.
      var enabledSet = {};
      for(var i=0;i<enabled.length;i++){
        var code = (enabled[i] || '').toString().trim();
        if(code) enabledSet[code.toLowerCase()] = true;
      }

      if(!available || available.length === 0){
        available = ['en'];
      }

      for(var k=0;k<available.length;k++){
        var c = (available[k] || '').toString().trim();
        if(!c) continue;
        var opt = document.createElement('option');
        opt.value = c;
        opt.textContent = c;
        opt.disabled = !enabledSet[c.toLowerCase()];
        localeSel.appendChild(opt);
      }

      localeSel.value = current;
    } catch(_){ }
  }

  async function saveLocaleSettings(){
    if(!localeSel) return;
    try {
      localeSel.disabled = true;
      var body = JSON.stringify({ localeCode: (localeSel.value || '').toString() });
      await fetch('/questboard/api/settings/locale', { method:'POST', headers: Object.assign({ 'Content-Type':'application/json' }, hdr), body: body });
    } catch(_){ }
    finally { localeSel.disabled = false; }
  }

  var chkAll = document.getElementById('qbShowAllEvents');
  var chkXmas = document.getElementById('qbShowChristmasEvents');
  var chkHall = document.getElementById('qbShowHalloweenEvents');
  var chkMortar = document.getElementById('qbShowMortarStrikesEvents');
  var chkArena = document.getElementById('qbShowArenaQuests');


  var hdr = { 'Accept': 'application/json' };

  var advToggle = document.getElementById('qbToggleAdvanced');
  var advBox = document.getElementById('qbAdvancedBox');
  var questIdToggle = document.getElementById('qbShowQuestIds');
  var questTypeToggle = document.getElementById('qbShowQuestType');
  var oppositeSideToggle = document.getElementById('qbShowOppositeSideQuests');

  var advKey = 'qb:showAdvancedSettings';
  var questIdKey = 'qb:showQuestIds';
  var questTypeKey = 'qb:showQuestType';
  var oppositeSideKey = 'qb:showOppositeSideQuests';

  function safeGet(key){
    try { return localStorage.getItem(key); } catch(_) { return null; }
  }

  function safeSet(key, value){
    try { localStorage.setItem(key, value); } catch(_){ }
  }

  function applyAdvanced(open){
    if(!advBox) return;
    advBox.classList.toggle('qb-advanced-open', !!open);
  }

  function applyQuestIds(show){
    document.body.classList.toggle('qb-show-quest-ids', !!show);
  }

  function applyQuestType(show){
    document.body.classList.toggle('qb-hide-quest-type', !show);
  }

  function profileLabel(p){
    if(!p) return '';
    var side = (p.side || '').toString();
    var lvl = (p.level || '').toString();
    var nick = (p.nickname || '').toString();
    var bits = [];
    if(nick) bits.push(nick);
    if(side) bits.push(side.toUpperCase());
    if(lvl) bits.push('L' + lvl);
    return bits.join(' · ');
  }

  function setProfilePreview(p){
    var lbl = profileLabel(p);
    profPrev.textContent = lbl || '—';
  }

  function setHeaderProfile(p){
    var n = document.getElementById('qbProfileName');
    var m = document.getElementById('qbProfileMeta');
    if(!n || !m) return;
    if(!p){ n.textContent='—'; m.textContent='—'; return; }
    var nick = (p.nickname || '').toString();
    var side = (p.side || '').toString();
    var lvl = (p.level || '').toString();
    n.textContent = nick || '—';
    var sidePart = side ? (side.toUpperCase() + ' ') : '';
    m.textContent = sidePart + 'Level ' + (lvl || '0');
  }

  async function loadProfiles(){
    try {
      var r = await fetch('/questboard/api/profiles', { cache:'no-store', headers: hdr });
      if(!r.ok) {
	        while(profSel.firstChild){ profSel.removeChild(profSel.firstChild); }
	        var optFail = document.createElement('option');
	        optFail.value = '';
	        optFail.textContent = '(Profiles unavailable)';
	        profSel.appendChild(optFail);
        return;
      }
      var j = await r.json();
      var ps = (j && j.profiles) || [];
      var selectedId = (j && j.selectedProfileId) ? j.selectedProfileId.toString() : '';

      // Get current selection from status (includes resolved profile info).
      var sr = await fetch('/questboard/api/status', { cache:'no-store', headers: hdr });
      var sj = sr.ok ? await sr.json() : null;
      var cur = (sj && sj.profile) || null;
      setHeaderProfile(cur);
      var curId = selectedId || ((cur && cur.profileId) ? cur.profileId : '');

      // Build options via DOM APIs to avoid quoting/escaping issues inside a C# verbatim string.
      while(profSel.firstChild){ profSel.removeChild(profSel.firstChild); }

      var found = false;
      for(var i=0;i<ps.length;i++){
        var p = ps[i] || {};
        var id = (p.profileId || '').toString();
        if(!id) continue;
        var lbl = profileLabel(p) || id;

        var opt = document.createElement('option');
        opt.value = id;
        opt.textContent = lbl;
        profSel.appendChild(opt);
        found = true;
      }

      if(!found){
        var opt0 = document.createElement('option');
        opt0.value = '';
        opt0.textContent = '(No profiles found)';
        profSel.appendChild(opt0);
      }

      if(curId){ profSel.value = curId; }
      setProfilePreview(curId ? (ps.find(function(x){return x.profileId==curId;}) || cur) : cur);

	    } catch(_){
	      try {
	        while(profSel.firstChild){ profSel.removeChild(profSel.firstChild); }
	        var optFail2 = document.createElement('option');
	        optFail2.value = '';
	        optFail2.textContent = '(Profiles unavailable)';
	        profSel.appendChild(optFail2);
	      } catch(__){}
    }
  }


  async function loadQuestVisibility(){
    try {
      var r = await fetch('/questboard/api/settings/quest-visibility', { cache:'no-store', headers: hdr });
      if(!r.ok) return;
      var j = await r.json();
      chkAll.checked = !!(j.showAllEventQuests);
      chkXmas.checked = !!(j.showChristmasEventQuests);
      chkHall.checked = !!(j.showHalloweenEventQuests);
      chkMortar.checked = !!(j.showMortarStrikesEventQuests);
      chkArena.checked = !!(j.showArenaQuests);
    } catch(_){}
  }

  async function saveQuestVisibility(){
    try {
      chkAll.disabled = true; chkXmas.disabled = true; chkHall.disabled = true; chkMortar.disabled = true; chkArena.disabled = true;
      var body = JSON.stringify({
        showAllEventQuests: !!chkAll.checked,
        showChristmasEventQuests: !!chkXmas.checked,
        showHalloweenEventQuests: !!chkHall.checked,
        showMortarStrikesEventQuests: !!chkMortar.checked,
        showArenaQuests: !!chkArena.checked
      });
      var r = await fetch('/questboard/api/settings/quest-visibility', { method:'POST', headers: Object.assign({ 'Content-Type':'application/json' }, hdr), body: body });
      // Even if POST fails, re-enable toggles.
      if(r.ok){
        // Rebuild runs async; poll status so user sees progress.
        poll();
      }
    } catch(_){}
    finally {
      chkAll.disabled = false; chkXmas.disabled = false; chkHall.disabled = false; chkMortar.disabled = false; chkArena.disabled = false;
    }
  }

  function normalizeState(o){
    if(!o) return { state:'', startedUtc:'', completedUtc:'', lastError:'' };
    return {
      state: o.state || '',
      startedUtc: o.startedUtc || '',
      completedUtc: o.completedUtc || '',
      lastError: o.lastError || ''
    };
  }

  function setState(o){
    var n = normalizeState(o);
    s.textContent = n.state;
    st.textContent = n.startedUtc;
    c.textContent = n.completedUtc;
    e.textContent = n.lastError;
  }

  async function get(){
    var r = await fetch('/questboard/api/admin/rebuild/status', { cache: 'no-store', headers: hdr });
    if(!r.ok){ try{ e.textContent = 'Status request failed (HTTP ' + r.status + ')'; } catch(_){} }
    var j = await r.json();
    var state = (j && j.state) ? j.state : j;
    setState(state);
    if(state && typeof state === 'object'){
      return state.state || '';
    }
    return state;
  }

  async function poll(){
    try {
      var st = await get();
      if(st === 'Building'){
        setTimeout(poll, 800);
      }
    } catch(_){ }
  }

  refresh.addEventListener('click', function(){ poll(); });
  btn.addEventListener('click', async function(){
    btn.disabled = true;
    try {
      var rr = await fetch('/questboard/api/admin/rebuild', { method: 'POST', headers: hdr });
      try { var jj = await rr.json(); if(jj && jj.state) { setState(jj.state); } } catch(_){ }
      if(!rr.ok) { try { e.textContent = 'Rebuild request failed (HTTP ' + rr.status + ')'; } catch(_){} }
    } finally {
      btn.disabled = false;
      poll();
    }
  });

  profSel.addEventListener('change', async function(){
    var id = (profSel.value || '').toString();
    if(!id) return;
    try {
      profSel.disabled = true;
      var body = JSON.stringify({ profileId: id });
      var r = await fetch('/questboard/api/settings/profile', { method:'POST', cache:'no-store', headers: Object.assign({ 'Content-Type':'application/json' }, hdr), body: body });
      if(r.ok) {
        try {
          var j = await r.json();
          var p = (j && j.profile) || null;
          setProfilePreview(p);
          setHeaderProfile(p);
        } catch(_){ setProfilePreview({ nickname: id }); }
      }
    } catch(_){ }
    finally { profSel.disabled = false; }
  })

  if(localeSel){ localeSel.addEventListener('change', function(){ saveLocaleSettings(); }); }

  function onVisibilityChanged(){
    saveQuestVisibility();
  }

  chkAll.addEventListener('change', onVisibilityChanged);
  chkXmas.addEventListener('change', onVisibilityChanged);
  chkHall.addEventListener('change', onVisibilityChanged);
  chkMortar.addEventListener('change', onVisibilityChanged);
  chkArena.addEventListener('change', onVisibilityChanged);
;

  if(advToggle){
    var advStored = safeGet(advKey);
    var advOpen = advStored === '1';
    advToggle.checked = advOpen;
    applyAdvanced(advOpen);
    advToggle.addEventListener('change', function(){
      var open = !!advToggle.checked;
      safeSet(advKey, open ? '1' : '0');
      applyAdvanced(open);
    });
  }

  if(questIdToggle){
    var questStored = safeGet(questIdKey);
    var questOpen = questStored === '1';
    questIdToggle.checked = questOpen;
    applyQuestIds(questOpen);
    questIdToggle.addEventListener('change', function(){
      var open = !!questIdToggle.checked;
      safeSet(questIdKey, open ? '1' : '0');
      applyQuestIds(open);
    });
  }

  if(questTypeToggle){
    var questTypeStored = safeGet(questTypeKey);
    var questTypeOpen = questTypeStored !== '0';
    questTypeToggle.checked = questTypeOpen;
    applyQuestType(questTypeOpen);
    questTypeToggle.addEventListener('change', function(){
      var open = !!questTypeToggle.checked;
      safeSet(questTypeKey, open ? '1' : '0');
      applyQuestType(open);
    });
  } else {
    applyQuestType(true);
  }

  if(oppositeSideToggle){
    var oppositeStored = safeGet(oppositeSideKey);
    var oppositeOpen = oppositeStored === '1';
    oppositeSideToggle.checked = oppositeOpen;
    oppositeSideToggle.addEventListener('change', function(){
      var open = !!oppositeSideToggle.checked;
      safeSet(oppositeSideKey, open ? '1' : '0');
    });
  }

  loadLocaleSettings();

  loadProfiles();
  loadQuestVisibility();
})();
""";
}
