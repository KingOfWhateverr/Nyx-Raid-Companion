using System;
using System.Collections.Generic;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

namespace NyxsQuestTracker.Server.Web;

/// <summary>
/// Server-rendered HTML/CSS for the QuestBoard Settings page.
/// <para>
/// IMPORTANT: SPT's mod validator rejects any mod folder that contains *.js or *.ts.
/// This renderer emits plain HTML and CSS only (inline script is embedded in the HTML response).
/// </para>
/// </summary>
internal sealed class QuestBoardSettingsPageRenderer : IQuestBoardPageRenderer
{
    internal static string Render(string url, QuestIndexProvider.IndexBuildStateSnapshot state)
    {
        var ctx = RenderContext.ForSettingsPage(
            url: url,
            css: QuestBoardPageCss.Css,
            state: state);

        return ((IQuestBoardPageRenderer)new QuestBoardSettingsPageRenderer()).Render(ctx);
    }

    string IQuestBoardPageRenderer.Render(RenderContext ctx)
    {
        if (ctx.IndexState is null)
        {
            throw new InvalidOperationException("Settings renderer requires IndexState on RenderContext.");
        }

        var state = ctx.IndexState;

        var w = new HtmlWriter(16 * 1024);

        w.Append("<!doctype html><html lang=\"en\"><head>");
        w.Append("<meta charset=\"utf-8\"/>");
        w.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
        w.Append("<title>Nyx's Quest Tracker - Settings</title>");
        w.Append("<style>").Append(ctx.Css).Append("\n");
        w.Append(@"
.card { border: 1px solid #2a2f3a; border-radius: 12px; padding: 12px; background: #0f1115; }
.row { display:flex; flex-wrap:wrap; gap: 10px 18px; align-items: baseline; }
.row > div { min-width: 220px; }
.ok { color: #86efac; }
.warn { color: #fde68a; }
.err { color: #fca5a5; }
.qb-disabled { opacity: 0.45; }
/* Ensure labels also look disabled (Firefox does not always gray label text automatically). */
.qb-disabled input { opacity: 0.9; }
");
        w.Append("</style>");
        w.Append("</head><body>");

        // Reuse the shared QuestBoard header/nav to keep view routing consistent across pages.
        // (Historically, Settings had its own nav that drifted from the main header.)
        QuestBoardHeaderRenderer.Render(
            w,
            view: "settings",
            trader: null,
            map: null,
            progressTab: null,
            hideCompleted: true,
            hideLocked: true,
            traderIds: Array.Empty<string>(),
            traderNameById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            traderAvatarById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            mapIds: Array.Empty<string>(),
            mapDisplayName: _ => "Unknown");

        w.Append("<main>");
        w.Append("<section class=\"card\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Index status</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label>State</label><div class=\"mono\" id=\"qbState\">").AppendEscaped(state.State).Append("</div></div>");
        w.Append("<div><label>StartedUtc</label><div class=\"mono\" id=\"qbStarted\">").AppendEscaped(state.StartedUtc ?? "").Append("</div></div>");
        w.Append("<div><label>CompletedUtc</label><div class=\"mono\" id=\"qbCompleted\">").AppendEscaped(state.CompletedUtc ?? "").Append("</div></div>");
        w.Append("</div>");
        w.Append("<div style=\"margin-top:10px;\"><label>LastError</label><div class=\"mono\" id=\"qbError\">").AppendEscaped(state.LastError ?? "").Append("</div></div>");

        w.Append("<div style=\"margin-top:14px; display:flex; gap:10px; flex-wrap:wrap;\">\n");
        w.Append("<button type=\"button\" id=\"qbRebuild\">Rebuild index</button>\n");
        w.Append("<button type=\"button\" class=\"secondary\" id=\"qbRefresh\">Refresh status</button>\n");
        w.Append("</div>\n");
        w.Append("<p class=\"sub\" style=\"margin-top:10px;\">Rebuild runs asynchronously. While building, APIs may return 503 until the index is ready.</p>");
        w.Append("</section>");

        // Milestone 4: Profile selection (server-side profiles; no client-side mod required).
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Active profile</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label for=\"qbProfile\">Profile</label><select id=\"qbProfile\" style=\"width:100%;\"><option value=\"\">Loading…</option></select></div>");
        w.Append("<div><label>Preview</label><div class=\"mono\" id=\"qbProfilePreview\">—</div></div>");
        w.Append("</div>");
        w.Append("<p class=\"sub\" style=\"margin-top:10px;\">Selecting a profile persists for the server and is used by <span class=\"mono\">/questboard/api/status</span>.</p>");
        w.Append("</section>");


        // Locale selection (Patch 3: discover options, but only English is enabled).
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Language</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label for=\"qbLocale\">Locale</label><select id=\"qbLocale\" style=\"width:100%;\"><option value=\"\">Loading…</option></select></div>");
        w.Append("<div><label>Note</label><div class=\"sub\">Only <span class=\"mono\">en</span> is selectable for now. Other locales are detected but disabled.</div></div>");
        w.Append("</div>");
        w.Append("<p class=\"sub\" style=\"margin-top:10px;\">Locale selection will control map/trader display names once additional language packs are enabled.</p>");
        w.Append("</section>");

        // Quest visibility
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Quest visibility</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label id=\"qbLblShowAllEvents\"><input type=\"checkbox\" id=\"qbShowAllEvents\"/> Show event quests</label></div>");
        w.Append("<div><label id=\"qbLblShowChristmasEvents\"><input type=\"checkbox\" id=\"qbShowChristmasEvents\"/> Show Christmas event quests</label></div>");
        w.Append("<div><label id=\"qbLblShowHalloweenEvents\"><input type=\"checkbox\" id=\"qbShowHalloweenEvents\"/> Show Halloween event quests</label></div>");
        w.Append("<div><label id=\"qbLblShowMortarStrikesEvents\"><input type=\"checkbox\" id=\"qbShowMortarStrikesEvents\"/> Show Mortar Strikes event quests</label></div>");
        w.Append("</div>");
        w.Append("<p class=\"sub\" style=\"margin-top:10px;\">Changing these options triggers an index rebuild and the quest tree will reflow.</p>");
        w.Append("</section>");

        // Advanced settings
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Advanced settings</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label><input type=\"checkbox\" id=\"qbToggleAdvanced\"/> Show advanced settings</label></div>");
        w.Append("</div>");
        w.Append("<div id=\"qbAdvancedBox\" class=\"qbAdvancedBox\">");
        w.Append("<div class=\"row\">");
        w.Append("<div><label><input type=\"checkbox\" id=\"qbShowQuestIds\"/> Display quest IDs</label></div>");
        w.Append("<div><label><input type=\"checkbox\" id=\"qbShowOppositeSideQuests\"/> Show opposite-side quests</label></div>");
        w.Append("</div>");
        w.Append("<p class=\"sub\" style=\"margin-top:6px;\">Shows quest and objective/condition IDs in the By Trader and By Map views.</p>");
        w.Append("<p class=\"sub\" style=\"margin-top:6px;\">Opposite-side quest visibility is a saved UI preference and will be wired into filtering in a future milestone.</p>");
        w.Append("</div>");
        w.Append("</section>");

        // Minimal inline script to call the rebuild endpoint and poll status.
        w.Append(@"
<script>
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

  var lblAll = document.getElementById('qbLblShowAllEvents');
  var lblXmas = document.getElementById('qbLblShowChristmasEvents');
  var lblHall = document.getElementById('qbLblShowHalloweenEvents');
  var lblMortar = document.getElementById('qbLblShowMortarStrikesEvents');

  var hdr = { 'Accept': 'application/json' };

  var advToggle = document.getElementById('qbToggleAdvanced');
  var advBox = document.getElementById('qbAdvancedBox');
  var questIdToggle = document.getElementById('qbShowQuestIds');
  var oppositeSideToggle = document.getElementById('qbShowOppositeSideQuests');

  var advKey = 'qb:showAdvancedSettings';
  var questIdKey = 'qb:showQuestIds';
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

      // Get current selection from status (includes resolved profile info).
      var sr = await fetch('/questboard/api/status', { cache:'no-store', headers: hdr });
      var sj = sr.ok ? await sr.json() : null;
      var cur = (sj && sj.profile) || null;
      setHeaderProfile(cur);
      var curId = (cur && cur.profileId) ? cur.profileId : '';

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
    } catch(_){}
  }

  async function saveQuestVisibility(){
    try {
      chkAll.disabled = true; chkXmas.disabled = true; chkHall.disabled = true; chkMortar.disabled = true;
      var body = JSON.stringify({
        showAllEventQuests: !!chkAll.checked,
        showChristmasEventQuests: !!chkXmas.checked,
        showHalloweenEventQuests: !!chkHall.checked,
        showMortarStrikesEventQuests: !!chkMortar.checked
      });
      var r = await fetch('/questboard/api/settings/quest-visibility', { method:'POST', headers: Object.assign({ 'Content-Type':'application/json' }, hdr), body: body });
      // Even if POST fails, re-enable toggles.
      if(r.ok){
        // Rebuild runs async; poll status so user sees progress.
        poll();
      }
    } catch(_){}
    finally {
      chkAll.disabled = false; chkXmas.disabled = false; chkHall.disabled = false; chkMortar.disabled = false;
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
      // This request both selects and persists the profile server-side.
      var r = await fetch('/questboard/api/status?profileId=' + encodeURIComponent(id), { cache:'no-store', headers: hdr });
      if(r.ok) {
        try {
          var j = await r.json();
          var p = (j && j.profile) || null;
          setProfilePreview(p);
        } catch(_){ setProfilePreview({ nickname: id }); }
      }
    } catch(_){ }
  })

  if(localeSel){ localeSel.addEventListener('change', function(){ saveLocaleSettings(); }); }

  function setEventSubTogglesDisabled(isDisabled){
    chkXmas.disabled = !!isDisabled;
    chkHall.disabled = !!isDisabled;
    chkMortar.disabled = !!isDisabled;

    // Apply explicit styling so the UI grays immediately (not just after a reload).
    if(lblXmas) lblXmas.classList.toggle('qb-disabled', !!isDisabled);
    if(lblHall) lblHall.classList.toggle('qb-disabled', !!isDisabled);
    if(lblMortar) lblMortar.classList.toggle('qb-disabled', !!isDisabled);
  }

  function onVisibilityChanged(){
    // Seasonal toggles only apply when event quests are enabled.
    setEventSubTogglesDisabled(!chkAll.checked);
    saveQuestVisibility();
  }

  chkAll.addEventListener('change', onVisibilityChanged);
  chkXmas.addEventListener('change', onVisibilityChanged);
  chkHall.addEventListener('change', onVisibilityChanged);
  chkMortar.addEventListener('change', onVisibilityChanged);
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
  loadQuestVisibility().then(function(){
    setEventSubTogglesDisabled(!chkAll.checked);
  });
})();
</script>
");

        w.Append("</main>");
        w.Append("</body></html>");
        return w.ToString();
    }

}
