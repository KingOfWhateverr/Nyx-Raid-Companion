using NyxsQuestTracker.Server.Web.Rendering;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardScriptsRenderer
{
    internal static void Render(HtmlWriter w)
    {
        w.Append("<script>(function(){var questIdKey='qb:showQuestIds';var questIdCls='qb-show-quest-ids';var questTypeKey='qb:showQuestType';var hideQuestTypeCls='qb-hide-quest-type';function applyQuestIds(v){if(v){document.body.classList.add(questIdCls);}else{document.body.classList.remove(questIdCls);}}function applyQuestType(v){if(v){document.body.classList.remove(hideQuestTypeCls);}else{document.body.classList.add(hideQuestTypeCls);}}var questIdsVal=null; var questTypeVal=null; try{questIdsVal=localStorage.getItem(questIdKey); questTypeVal=localStorage.getItem(questTypeKey);}catch(e){} applyQuestIds(questIdsVal==='1'); applyQuestType(questTypeVal!=='0'); window.addEventListener('storage', function(e){ if(!e) return; if(e.key===questIdKey){ applyQuestIds(e.newValue==='1'); } if(e.key===questTypeKey){ applyQuestType(e.newValue!=='0'); } });}());</script>");

        // Keep table headers aligned below the sticky page header, even when the header height changes.
        w.Append("<script>(function(){function set(){var h=document.querySelector('header');if(!h)return;document.documentElement.style.setProperty('--qbhdr',h.getBoundingClientRect().height+'px');}set();window.addEventListener('resize',set);}());</script>");

        // Milestone 4: lightweight polling to map profile progress onto rendered rows.
        w.Append("<script>(function(){\n" +
                 "var root='/questboard';\n" +
                 "var lastStatusVersion='';\n" +
                 "var lastIndexVersion='';\n" +
                 "var lastQuestStatusById=null;\n" +
                 "var lastTraderInfoById=null;\n" +
                 "var lastObjectiveStateById=null;\n" +
                 "var lastObjectiveProgressById=null;\n" +
                 "var lastObjectiveQuantityById=null;\n" +
                 "var delayMs=5000;\n" +
                 "var timer=null;\n" +
                 "var header={ 'Accept':'application/json' };\n" +
                 "var view=(document.body.getAttribute('data-qb-view')||'').toString().toLowerCase();\n" +
                 "var progressTab=(document.body.getAttribute('data-qb-progress-tab')||'').toString().toLowerCase();\n" +
                 "var isProgress=(view==='progress') || (progressTab && progressTab.length>0);\n" +
                 "var isTableView=(view==='trader'||view==='map'||view==='name');\n" +
                 "var revealed=false; function reveal(){ if(revealed) return; revealed=true; document.body.classList.remove('qb-prehide'); }\n" +
                 "if(!isTableView){ reveal(); } else { setTimeout(reveal, 1500); }\n" +
                 "function pkey(id){return 'qb:cb:'+id;}\nfunction restoreCb(id){var el=document.getElementById(id); if(!el) return null; var v=null; try{v=sessionStorage.getItem(pkey(id));}catch(e){} if(v==='1') el.checked=true; else if(v==='0') el.checked=false; return el; }\nfunction bindPersist(id,onChange){var el=restoreCb(id); if(!el) return; el.addEventListener('change',function(){ try{sessionStorage.setItem(pkey(id), el.checked?'1':'0');}catch(e){} if(onChange) onChange(); });}\n" +
                 "function glyph(s){return s===0?'✓':'✕';}\n" +
                 "function cls(s){return s===0?'is-complete':(s===1?'is-inprogress':'is-unknown');}\n" +
                 "function schedule(nextMs){ if(timer) clearTimeout(timer); timer=setTimeout(tick,nextMs); }\n" +
                 "function mapsEqual(a,b){ if(!a||!b) return false; var ka=Object.keys(a); var kb=Object.keys(b); if(ka.length!==kb.length) return false; for(var i=0;i<ka.length;i++){ var k=ka[i]; if(a[k]!==b[k]) return false; } return true; }\n" +
                 "function backoff(unchanged){ if(!unchanged){ delayMs=5000; return; } if(delayMs===5000) delayMs=15000; else if(delayMs===15000) delayMs=30000; else delayMs=60000; }\n" +
                 "function setProfileLabel(p){ var n=document.getElementById('qbProfileName'); var m=document.getElementById('qbProfileMeta'); var s=document.getElementById('qbProfileSide'); var l=document.getElementById('qbProfileLevel'); if(!n||!m||!s||!l) return; if(!p){ n.textContent='—'; s.textContent='—'; l.textContent='Lvl —'; m.textContent='Active profile'; return; } var nick=(p.nickname||'').toString(); var side=(p.side||'').toString(); var lvl=(typeof p.level==='number'?p.level:(parseInt(p.level)||0)); n.textContent=nick||'—'; var sideTxt=side?side.toUpperCase():'Unknown'; s.textContent=sideTxt; l.textContent='Lvl ' + lvl; m.textContent='Active profile'; }\n" +
                 "function uiFlag(id, def){ var el=document.getElementById(id); if(!el) return def; return !!el.checked; }\n" +
                 "function questStatusClass(status){\n" +
                 "  switch(status){\n" +
                 "    case 2: case 3: return 'is-status-active';\n" +
                 "    case 4: return 'is-status-complete';\n" +
                 "    case 5: case 6: case 7: case 8: return 'is-status-failed';\n" +
                 "    case 0: case 1: case 9: return 'is-status-inactive';\n" +
                 "    default: return 'is-status-inactive';\n" +
                 "  }\n" +
                 "}\n" +
                 "function questStatusText(status){\n" +
                 "  switch(status){\n" +
                 "    case 0: return 'Locked';\n" +
                 "    case 1: return 'Ready to Start';\n" +
                 "    case 2: return 'In Progress';\n" +
                 "    case 3: return 'Ready to Turn In';\n" +
                 "    case 4: return 'Success';\n" +
                 "    case 5: return 'Failed';\n" +
                 "    case 6: return 'Failed (Restartable)';\n" +
                 "    case 7: return 'Marked as Failed';\n" +
                 "    case 8: return 'Expired';\n" +
                 "    case 9: return 'Locked (Delayed)';\n" +
                 "    default: return 'Locked';\n" +
                 "  }\n" +
                 "}\n" +
                 "function shouldHideQuest(status){\n" +
                 "  var hideCompleted = uiFlag('qbHideCompleted', true);\n" +
                 "  var hideLocked = uiFlag('qbHideLocked', true);\n" +
                 "  if(hideCompleted && status===4) return true;\n" +
                 "  if(hideLocked && (status===0 || status===1 || status===9)) return true;\n" +
                 "  return false;\n" +
                 "}\n" +
                 "function applyQuestVisibility(){\n" +
                 "  if(isProgress) return;\n" +
                 "  if(!lastQuestStatusById) return;\n" +
                 "  var rows=document.querySelectorAll('tr[data-quest-id], .qbQuestPaneRow[data-quest-id], .qbQuestPaneDetail[data-quest-id]');\n" +
                 "  for(var i=0;i<rows.length;i++){\n" +
                 "    var tr=rows[i];\n" +
                 "    var qid=tr.getAttribute('data-quest-id');\n" +
                 "    if(!qid){ tr.classList.remove('qbHidden'); continue; }\n" +
                 "    var st=lastQuestStatusById[qid];\n" +
                 "    if(typeof st!=='number') st=0;\n" +
                 "    if(shouldHideQuest(st)) tr.classList.add('qbHidden'); else tr.classList.remove('qbHidden');\n" +
                 "  }\n" +
                 "  var links=document.querySelectorAll('.qbQuestLink[data-quest-id]');\n" +
                 "  for(var q=0;q<links.length;q++){\n" +
                 "    var l=links[q];\n" +
                 "    var qid2=l.getAttribute('data-quest-id')||'';\n" +
                 "    var st2=lastQuestStatusById[qid2];\n" +
                 "    if(typeof st2!=='number') st2=0;\n" +
                 "    l.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');\n" +
                 "    l.classList.add(questStatusClass(st2));\n" +
                 "  }\n" +
                 "  var statusBadges=document.querySelectorAll('.qbQuestStatusBadge[data-quest-id]');\n" +
                 "  for(var b=0;b<statusBadges.length;b++){\n" +
                 "    var badge=statusBadges[b];\n" +
                 "    var qidB=badge.getAttribute('data-quest-id')||'';\n" +
                 "    var stB=lastQuestStatusById[qidB];\n" +
                 "    if(typeof stB!=='number') stB=0;\n" +
                 "    badge.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');\n" +
                 "    badge.classList.add(questStatusClass(stB));\n" +
                 "    badge.textContent=questStatusText(stB);\n" +
                 "  }\n" +
                 "  var statusDots=document.querySelectorAll('.qbQuestStatusDot[data-quest-id]');\n" +
                 "  for(var bd=0;bd<statusDots.length;bd++){\n" +
                 "    var dot=statusDots[bd];\n" +
                 "    var qidD=dot.getAttribute('data-quest-id')||'';\n" +
                 "    var stD=lastQuestStatusById[qidD];\n" +
                 "    if(typeof stD!=='number') stD=0;\n" +
                 "    dot.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');\n" +
                 "    dot.classList.add(questStatusClass(stD));\n" +
                 "    dot.setAttribute('title', questStatusText(stD));\n" +
                 "  }\n" +
                 "  var nodes=document.querySelectorAll('.graphnodewrap[data-questid] .graphnode');\n" +
                 "  for(var gn=0;gn<nodes.length;gn++){\n" +
                 "    var node=nodes[gn];\n" +
                 "    var wrap=node.parentNode;\n" +
                 "    var qid3=(wrap&&wrap.getAttribute)?(wrap.getAttribute('data-questid')||''):'';\n" +
                 "    var st3=lastQuestStatusById[qid3];\n" +
                 "    if(typeof st3!=='number') st3=0;\n" +
                 "    node.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');\n" +
                 "    node.classList.add(questStatusClass(st3));\n" +
                 "  }\n" +
                 "  var graphBadges=document.querySelectorAll('.graphStatusBadge[data-quest-id]');\n" +
                 "  for(var gb=0;gb<graphBadges.length;gb++){\n" +
                 "    var gBadge=graphBadges[gb];\n" +
                 "    var qidG=gBadge.getAttribute('data-quest-id')||'';\n" +
                 "    var stG=lastQuestStatusById[qidG];\n" +
                 "    if(typeof stG!=='number') stG=0;\n" +
                 "    gBadge.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');\n" +
                 "    gBadge.classList.add(questStatusClass(stG));\n" +
                 "    var txt=gBadge.querySelector('.graphStatusBadgeText');\n" +
                 "    if(txt){ txt.textContent=questStatusText(stG); }\n" +
                 "  }\n" +
                 "  if(!isTableView) return;\n" +
                 "  var tables=document.querySelectorAll('table');\n" +
                 "  for(var t=0;t<tables.length;t++){\n" +
                 "    var rs=tables[t].querySelectorAll('tbody tr');\n" +
                 "    for(var j=0;j<rs.length;j++){\n" +
                 "      var r=rs[j];\n" +
                 "      if(!r.classList.contains('qbQuestHdr')) continue;\n" +
                 "      var anyVisible=false;\n" +
                 "      for(var k=j+1;k<rs.length;k++){\n" +
                 "        var rr=rs[k];\n" +
                 "        if(rr.classList.contains('qbQuestHdr')) break;\n" +
                 "        if(!rr.classList.contains('qbHidden')){ anyVisible=true; break; }\n" +
                 "      }\n" +
                 "      if(anyVisible) r.classList.remove('qbHidden'); else r.classList.add('qbHidden');\n" +
                 "    }\n" +
                 "  }\n" +
                "  var sections=document.querySelectorAll('section.map');\n" +
                "  for(var s=0;s<sections.length;s++){\n" +
                "    var sec=sections[s];\n" +
                "    var any=false;\n" +
                "    var rs=sec.querySelectorAll('[data-qb-quest-row][data-quest-id], tbody tr[data-quest-id]');\n" +
                "    for(var i2=0;i2<rs.length;i2++){ if(!rs[i2].classList.contains('qbHidden')){ any=true; break; } }\n" +
                "    sec.style.display = any ? '' : 'none';\n" +
                "  }\n" +
                "  var paneRows=document.querySelectorAll('.qbQuestPaneRows');\n" +
                "  for(var pr=0;pr<paneRows.length;pr++){\n" +
                "    var paneRow=paneRows[pr];\n" +
                "    var children=paneRow.children;\n" +
                "    for(var c=0;c<children.length;c++){\n" +
                "      var child=children[c];\n" +
                "      if(!child.classList || !child.classList.contains('qbQuestPaneSectionHeader')) continue;\n" +
                "      var anyInSection=false;\n" +
                "      for(var n=c+1;n<children.length;n++){\n" +
                "        var next=children[n];\n" +
                "        if(next.classList && next.classList.contains('qbQuestPaneSectionHeader')) break;\n" +
                "        if(next.classList && next.classList.contains('qbQuestPaneRow') && !next.classList.contains('qbHidden')){ anyInSection=true; break; }\n" +
                "      }\n" +
                "      child.classList.toggle('qbHidden', !anyInSection);\n" +
                "    }\n" +
                "  }\n" +
                "  if(window.__qbEnsureQuestPane){ window.__qbEnsureQuestPane(); }\n" +
                 "}\n" +
                 "function applyProgressItemStats(){\n" +
                 "  if(!isProgress || progressTab!=='items') return;\n" +
                 "  if(!lastObjectiveStateById && !lastObjectiveProgressById) return;\n" +
                 "  var rows=document.querySelectorAll('[data-qb-item-objective-progress]');\n" +
                 "  for(var i=0;i<rows.length;i++){\n" +
                 "    var row=rows[i];\n" +
                 "    var oid=(row.getAttribute('data-objective-id')||'').toString();\n" +
                 "    var pr=lastObjectiveProgressById?lastObjectiveProgressById[oid]:null;\n" +
                 "    var pct=0; var cur=0; var req=0;\n" +
                 "    if(pr){ var parts=pr.split('/'); if(parts.length>=3){ cur=parseInt(parts[0]||'0',10)||0; req=parseInt(parts[1]||'0',10)||0; pct=parseInt(parts[2]||'0',10)||0; } }\n" +
                 "    else { var st=lastObjectiveStateById?lastObjectiveStateById[oid]:2; if(typeof st!=='number') st=2; pct=(st===0)?100:((st===1)?50:0); }\n" +
                 "    var fill=row.querySelector('.qbItemProgressFill');\n" +
                 "    if(fill) fill.style.width=pct+'%';\n" +
                 "    var bar=row.querySelector('.qbItemProgressBar');\n" +
                 "    if(bar) bar.setAttribute('aria-valuenow', pct.toString());\n" +
                 "    var pctEl=row.querySelector('[data-qb-item-objective-percent]');\n" +
                 "    if(pctEl) pctEl.textContent=pct+'%';\n" +
                 "    var cntEl=row.querySelector('[data-qb-item-objective-count]');\n" +
                 "    if(cntEl){ if(req>0) cntEl.textContent=cur+'/'+req; else cntEl.textContent='—'; }\n" +
                 "  }\n" +
                 "  var groups=document.querySelectorAll('[data-qb-item-group-progress]');\n" +
                 "  for(var g=0;g<groups.length;g++){\n" +
                 "    var grp=groups[g];\n" +
                 "    var idsRaw=(grp.getAttribute('data-objective-ids')||'').toString();\n" +
                 "    var ids=idsRaw?idsRaw.split(',').filter(function(x){return x; }):[];\n" +
                 "    var total=parseInt(grp.getAttribute('data-objective-count')||ids.length||0,10)||0;\n" +
                 "    var curSum=0; var reqSum=0; var weighted=0; var done=0;\n" +
                 "    for(var j=0;j<ids.length;j++){\n" +
                 "      var id=ids[j];\n" +
                 "      var pr2=lastObjectiveProgressById?lastObjectiveProgressById[id]:null;\n" +
                 "      if(pr2){ var parts2=pr2.split('/'); if(parts2.length>=3){ var c=parseInt(parts2[0]||'0',10)||0; var r=parseInt(parts2[1]||'0',10)||0; if(c<0)c=0; if(r<0)r=0; curSum+=c; reqSum+=r; if(r>0 && c>=r) done++; } }\n" +
                 "      else { var st2=lastObjectiveStateById?lastObjectiveStateById[id]:2; if(typeof st2!=='number') st2=2; if(st2===0){ weighted+=1; done++; } else if(st2===1){ weighted+=0.5; } }\n" +
                 "    }\n" +
                 "    var pct=0;\n" +
                 "    if(reqSum>0){ pct=Math.round((curSum/reqSum)*100); }\n" +
                 "    else { pct=total>0?Math.round((weighted/total)*100):0; }\n" +
                 "    var fill2=grp.querySelector('.qbItemProgressFill');\n" +
                 "    if(fill2) fill2.style.width=pct+'%';\n" +
                 "    var bar2=grp.querySelector('.qbItemProgressBar');\n" +
                 "    if(bar2) bar2.setAttribute('aria-valuenow', pct.toString());\n" +
                 "    var pctEl2=grp.querySelector('[data-qb-item-group-percent]');\n" +
                 "    if(pctEl2) pctEl2.textContent=pct+'%';\n" +
                 "    var countEl=grp.querySelector('[data-qb-item-group-count]');\n" +
                 "    if(!countEl){\n" +
                 "      var host=grp.closest('[data-qb-item-group], [data-qb-item-detail]');\n" +
                 "      if(host) countEl=host.querySelector('[data-qb-item-group-count]');\n" +
                 "    }\n" +
                 "    if(countEl){ if(reqSum>0) countEl.textContent=curSum+'/'+reqSum; else countEl.textContent=done+'/'+total; }\n" +
                 "  }\n" +
                 "}\n" +
                 "function applyProgressQuestStats(){\n" +
                 "  if(!isProgress || progressTab!=='quests') return;\n" +
                 "  if(!lastQuestStatusById) return;\n" +
                 "  var cards=document.querySelectorAll('[data-qb-progress-quest]');\n" +
                 "  for(var i=0;i<cards.length;i++){\n" +
                 "    var card=cards[i];\n" +
                 "    var idsRaw=(card.getAttribute('data-quest-ids')||'').toString();\n" +
                 "    var ids=idsRaw?idsRaw.split(',').filter(function(x){return x; }):[];\n" +
                 "    var total=parseInt(card.getAttribute('data-quest-count')||ids.length||0,10)||0;\n" +
                 "    var done=0;\n" +
                 "    for(var j=0;j<ids.length;j++){\n" +
                 "      var st=lastQuestStatusById[ids[j]];\n" +
                 "      if(st===4) done++;\n" +
                 "    }\n" +
                 "    var pct=total>0?Math.round((done/total)*100):0;\n" +
                 "    var fill=card.querySelector('.qbProgressBarFill');\n" +
                 "    if(fill) fill.style.width=pct+'%';\n" +
                 "    var bar=card.querySelector('.qbProgressBar');\n" +
                 "    if(bar) bar.setAttribute('aria-valuenow', pct.toString());\n" +
                 "    var pctEl=card.querySelector('[data-qb-progress-percent]');\n" +
                 "    if(pctEl) pctEl.textContent=pct+'%';\n" +
                 "    var countEl=card.querySelector('[data-qb-progress-count]');\n" +
                 "    if(countEl) countEl.textContent=done+'/'+total;\n" +
                 "  }\n" +
                 "}\n" +
                 "function applyProgressLockedState(){\n" +
                 "  if(!isProgress || progressTab!=='quests') return;\n" +
                 "  var cards=document.querySelectorAll('[data-qb-progress-quest]');\n" +
                 "  for(var i=0;i<cards.length;i++){\n" +
                 "    var c=cards[i];\n" +
                 "    var tid=(c.getAttribute('data-trader-id')||'').toString();\n" +
                 "    var unlocked=undefined;\n" +
                 "    if(c.getAttribute('data-qb-unlock-quest')==='1'){\n" +
                 "      var complete=c.getAttribute('data-qb-unlock-complete');\n" +
                 "      if(complete==='1') unlocked=true; else if(complete==='0') unlocked=false;\n" +
                 "    }\n" +
                 "    if(unlocked===undefined && lastTraderInfoById){\n" +
                 "      var inf=lastTraderInfoById[tid];\n" +
                 "      var rawUnlock=(inf ? inf.unlocked : undefined);\n" +
                 "      if(rawUnlock===true || rawUnlock===false) unlocked=rawUnlock;\n" +
                 "      else if(typeof rawUnlock==='number') unlocked=(rawUnlock!==0);\n" +
                 "      else if(typeof rawUnlock==='string'){ var v=rawUnlock.toLowerCase(); if(v==='true' || v==='1') unlocked=true; else if(v==='false' || v==='0') unlocked=false; }\n" +
                 "    }\n" +
                 "    var locked=(unlocked===false);\n" +
                 "    c.classList.toggle('qbProgressLocked', locked);\n" +
                 "  }\n" +
                 "}\n" +
                 "function applyProgressUnlockStats(){\n" +
                 "  if(!isProgress || progressTab!=='quests') return;\n" +
                 "  if(!lastQuestStatusById) return;\n" +
                 "  var cards=document.querySelectorAll('[data-qb-unlock-quest]');\n" +
                 "  for(var i=0;i<cards.length;i++){\n" +
                 "    var card=cards[i];\n" +
                 "    var idsRaw=(card.getAttribute('data-unlock-quest-ids')||'').toString();\n" +
                 "    var ids=idsRaw?idsRaw.split(',').filter(function(x){return x; }):[];\n" +
                 "    var total=parseInt(card.getAttribute('data-unlock-count')||ids.length||0,10)||0;\n" +
                 "    var done=0;\n" +
                 "    for(var j=0;j<ids.length;j++){\n" +
                 "      var st=lastQuestStatusById[ids[j]];\n" +
                 "      if(st===4) done++;\n" +
                 "    }\n" +
                 "    var complete=(total>0 && done>=total);\n" +
                 "    card.setAttribute('data-qb-unlock-complete', complete ? '1' : '0');\n" +
                 "    var pct=total>0?Math.round((done/total)*100):0;\n" +
                 "    var fill=card.querySelector('.qbProgressUnlockFill');\n" +
                 "    if(fill) fill.style.width=pct+'%';\n" +
                 "    var bar=card.querySelector('.qbProgressUnlockBar');\n" +
                 "    if(bar) bar.setAttribute('aria-valuenow', pct.toString());\n" +
                 "    var pctEl=card.querySelector('[data-qb-unlock-percent]');\n" +
                 "    if(pctEl) pctEl.textContent=pct+'%';\n" +
                 "    var countEl=card.querySelector('[data-qb-unlock-count]');\n" +
                 "    if(countEl) countEl.textContent=done+'/'+total;\n" +
                 "  }\n" +
                 "  applyProgressLockedState();\n" +
                 "}\n" +
                 "function initQuestPaneLayout(){\n  if(!(view==='trader' || view==='map')) return;\n  var panes=document.querySelectorAll('[data-qb-quest-pane]');\n  if(!panes.length) return;\n  function rowKey(row){ return (row.getAttribute('data-qb-pane-key')||row.getAttribute('data-quest-id')||'').toString(); }\n  function activate(pane,key){\n    if(!pane || !key) return;\n    var rows=pane.querySelectorAll('.qbQuestPaneRow[data-quest-id]');\n    var details=pane.querySelectorAll('.qbQuestPaneDetail[data-quest-id]');\n    for(var i=0;i<rows.length;i++){\n      var r=rows[i];\n      r.classList.toggle('active', rowKey(r)===key);\n    }\n    for(var j=0;j<details.length;j++){\n      var d=details[j];\n      var dkey=(d.getAttribute('data-qb-pane-key')||d.getAttribute('data-quest-id')||'').toString();\n      d.classList.toggle('active', dkey===key);\n    }\n    pane.setAttribute('data-qb-active-pane-key', key);\n  }\n  function ensure(pane){\n    var activeKey=(pane.getAttribute('data-qb-active-pane-key')||'').toString();\n    var rows=pane.querySelectorAll('.qbQuestPaneRow[data-quest-id]');\n    var activeRow=null;\n    for(var i=0;i<rows.length;i++){\n      if(rowKey(rows[i])===activeKey){ activeRow=rows[i]; break; }\n    }\n    if(activeRow && !activeRow.classList.contains('qbHidden')){ activate(pane, activeKey); return; }\n    var first=pane.querySelector('.qbQuestPaneRow[data-quest-id]:not(.qbHidden)');\n    if(first){ activate(pane, rowKey(first)); return; }\n    var details=pane.querySelectorAll('.qbQuestPaneDetail[data-quest-id]');\n    for(var d=0;d<details.length;d++){ details[d].classList.remove('active'); }\n    pane.setAttribute('data-qb-active-pane-key','');\n  }\n  for(var p=0;p<panes.length;p++){\n    (function(pane){\n      var rows=pane.querySelectorAll('.qbQuestPaneRow[data-quest-id]');\n      for(var i=0;i<rows.length;i++){\n        (function(row){\n          row.addEventListener('click', function(ev){\n            if(ev && ev.target && ev.target.closest && ev.target.closest('.qbQuestLink')) return;\n            var key=rowKey(row);\n            if(key) activate(pane, key);\n          });\n          row.addEventListener('keydown', function(ev){\n            if(!ev) return;\n            if(ev.key==='Enter' || ev.key===' '){\n              ev.preventDefault();\n              var key=rowKey(row);\n              if(key) activate(pane, key);\n            }\n          });\n        })(rows[i]);\n      }\n      ensure(pane);\n    })(panes[p]);\n  }\n  window.__qbEnsureQuestPane=function(){\n    for(var i=0;i<panes.length;i++){ ensure(panes[i]); }\n  };\n}\n" +
                 "function initItemsLayout(){\n" +
                 "  if(!isProgress || progressTab!=='items') return;\n" +
                 "  var rows=document.querySelectorAll('[data-qb-item-group]');\n" +
                 "  var details=document.querySelectorAll('[data-qb-item-detail]');\n" +
                 "  if(!rows.length || !details.length) return;\n" +
                 "  function setActive(index){\n" +
                 "    var key=index.toString();\n" +
                 "    for(var i=0;i<rows.length;i++){\n" +
                 "      var row=rows[i];\n" +
                 "      var active=(row.getAttribute('data-qb-item-group')||'')===key;\n" +
                 "      row.classList.toggle('active', active);\n" +
                 "    }\n" +
                 "    for(var j=0;j<details.length;j++){\n" +
                 "      var detail=details[j];\n" +
                 "      var activeDetail=(detail.getAttribute('data-qb-item-detail')||'')===key;\n" +
                 "      detail.classList.toggle('active', activeDetail);\n" +
                 "    }\n" +
                 "  }\n" +
                 "  for(var r=0;r<rows.length;r++){\n" +
                 "    rows[r].addEventListener('click', function(){\n" +
                 "      var idx=parseInt(this.getAttribute('data-qb-item-group')||'0',10)||0;\n" +
                 "      setActive(idx);\n" +
                 "    });\n" +
                 "  }\n" +
                 "  setActive(0);\n" +
                 "}\n" +
                 "function applyTraderInfo(traders){\n" +
                 "  if(!traders) return;\n" +
                 "  var map={};\n" +
                 "  for(var i=0;i<traders.length;i++){\n" +
                 "    var t=traders[i]||{};\n" +
                 "    var id=(t.traderId||'').toString();\n" +
                 "    if(id) map[id]=t;\n" +
                 "  }\n" +
                 "  lastTraderInfoById=map;\n" +
                 "  var labels=document.querySelectorAll('[data-qb-trader-loyalty]');\n" +
                 "  for(var j=0;j<labels.length;j++){\n" +
                 "    var el=labels[j];\n" +
                 "    var id2=(el.getAttribute('data-trader-id')||'').toString();\n" +
                 "    var info=map[id2];\n" +
                 "    var lvl=(info&&info.loyaltyLevel);\n" +
                 "    el.textContent=(typeof lvl==='number' || typeof lvl==='string') ? lvl.toString() : '—';\n" +
                 "  }\n" +
                 "  applyProgressLockedState();\n" +
                 "}\n" +
                 "function bindToggle(id){ bindPersist(id, applyQuestVisibility); }\n" +
                 "bindToggle('qbHideCompleted'); bindToggle('qbHideLocked');\n" +
                 "async function tick(){\n" +
                 "  try{\n" +
                 "    if(document.visibilityState==='hidden'){ schedule(15000); return; }\n" +
                 "    var r=await fetch(root+'/api/status',{cache:'no-store',headers:header});\n" +
                 "    if(!r.ok){ schedule(delayMs); return; }\n" +
                 "    var d=await r.json();\n" +
                 "    setProfileLabel((d&&d.profile)||null);\n" +
                 "    var traderData=(d&&d.traders)||[];\n" +
                 "    applyTraderInfo(traderData);\n" +
                 "    var iv=(d&&d.indexVersion)||'';\n" +
                 "    if(iv){ if(!lastIndexVersion) lastIndexVersion=iv; else if(iv!==lastIndexVersion){ window.location.reload(); return; } }\n" +
                 "    var sv=(d&&d.statusVersion)||'';\n" +
                 "    if(!sv){ schedule(delayMs); return; }\n" +
                 "    var obj={};\n" +
                 "    var objp={};\n" +
                 "    var objq={};\n" +
                 "    var qs=(d&&d.quests)||[];\n" +
                 "    var qst={};\n" +
                 "    for(var i=0;i<qs.length;i++){\n" +
                 "      var q=qs[i]||{};\n" +
                 "      if(q.questId) qst[q.questId]=q.status;\n" +
                 "      var os=q.objectives||[];\n" +
                 "      for(var j=0;j<os.length;j++){ var o=os[j]||{}; if(o.objectiveId){ obj[o.objectiveId]=o.state; var p=o.progress; if(p && (typeof p.current!=='undefined') && (typeof p.required!=='undefined') && (typeof p.percent!=='undefined')){ objp[o.objectiveId]=p.current+'/'+p.required+'/'+p.percent; } var qn=o.quantity; if(qn && (typeof qn.current!=='undefined') && (typeof qn.required!=='undefined')){ objq[o.objectiveId]='('+qn.current+' / '+qn.required+') '; } else if(p && (typeof p.current!=='undefined') && (typeof p.required!=='undefined')){ objq[o.objectiveId]='('+p.current+' / '+p.required+') '; } } }\n" +
                 "    }\n" +
                 "    var changed = (!lastStatusVersion || sv!==lastStatusVersion);\n" +
                 "    if(!changed){ if(!mapsEqual(lastQuestStatusById, qst) || !mapsEqual(lastObjectiveStateById, obj) || !mapsEqual(lastObjectiveProgressById, objp) || !mapsEqual(lastObjectiveQuantityById, objq)) changed=true; }\n" +
                 "    if(changed){\n" +
                 "      lastStatusVersion = sv;\n" +
                 "      lastQuestStatusById = qst;\n" +
                 "      lastObjectiveStateById = obj;\n" +
                 "      lastObjectiveProgressById = objp;\n" +
                 "      lastObjectiveQuantityById = objq;\n" +
                 "      var els=document.querySelectorAll('.qbObjState');\n" +
                 "      for(var k=0;k<els.length;k++){\n" +
                 "        var el=els[k];\n" +
                 "        var id=el.getAttribute('data-objective-id');\n" +
                 "        if(!id) continue;\n" +
                 "        var st=obj[id];\n" +
                 "        if(typeof st!=='number') st=2;\n" +
                 "        el.textContent=glyph(st);\n" +
                 "        el.classList.remove('is-complete','is-inprogress','is-unknown');\n" +
                 "        el.classList.add(cls(st));\n" +
                 "      }\n" +
                 "      var qtyEls=document.querySelectorAll('[data-objective-quantity]');\n" +
                 "      for(var m=0;m<qtyEls.length;m++){\n" +
                 "        var qel=qtyEls[m];\n" +
                 "        var qid=qel.getAttribute('data-objective-quantity');\n" +
                 "        if(!qid){ qel.textContent=''; continue; }\n" +
                 "        qel.textContent=(objq[qid]||'');\n" +
                 "      }\n" +
                 "      applyQuestVisibility();\n" +
                 "      applyProgressQuestStats();\n" +
                 "      applyProgressUnlockStats();\n" +
                 "      applyProgressItemStats();\n" +
                 "      reveal();\n" +
                 "    }\n" +
                 "    backoff(!changed);\n" +
                 "    schedule(delayMs);\n" +
                 "  }catch(e){ schedule(delayMs); }\n" +
                 "}\n" +
                 "async function initHideout(){\n" +
                 "  if(!isProgress || progressTab!=='hideout') return;\n" +
                 "  var listEl=document.getElementById('qbHideoutAreas');\n" +
                 "  var infoEl=document.getElementById('qbHideoutInfo');\n" +
                 "  if(!listEl || !infoEl) return;\n" +
                 "  try{\n" +
                 "    var r=await fetch(root+'/api/hideout',{cache:'no-store',headers:header});\n" +
                 "    if(!r.ok){ listEl.innerHTML='<div class=\"dim\">Failed to load.</div>'; return; }\n" +
                 "    var d=await r.json();\n" +
                 "    var areas=(d&&d.areas)||[];\n" +
                 "    if(!areas.length){ listEl.innerHTML='<div class=\"dim\">No hideout data.</div>'; return; }\n" +
                 "    var selected=(areas[0]&&areas[0].type)||0;\n" +
                 "    function pct01(x){ if(typeof x!=='number') return 0; if(x<0) return 0; if(x>1) return 1; return x; }\n" +
                 "    function esc(s){ return (s||'').toString().replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/\"/g,'&quot;').replace(/'/g,'&#39;'); }\n" +
                 "    function renderList(){\n" +
                 "      var html='';\n" +
                 "      for(var i=0;i<areas.length;i++){\n" +
                 "        var a=areas[i]||{};\n" +
                 "        var t=(a.type||0);\n" +
                 "        var active=(t===selected);\n" +
                 "        var lvl=(typeof a.currentLevel==='number')?a.currentLevel:0;\n" +
                 "        var max=(typeof a.maxLevel==='number')?a.maxLevel:0;\n" +
                 "        var p=Math.round(pct01(a.progress01)*100);\n" +
                 "        var constructing=!!a.isConstructing;\n" +
                 "        html+='<div class=\"qbHideoutAreaRow'+(active?' active':'')+'\" data-area-type=\"'+t+'\">';\n" +
                 "        html+='<div class=\"qbHideoutAreaTop\">';\n" +
                 "        html+='<div class=\"qbHideoutAreaName\">'+esc(a.name||('Area '+t))+'</div>';\n" +
                 "        html+='<div class=\"qbHideoutAreaMeta\">Lv '+lvl+'/'+max+(constructing?' • constructing':'')+'</div>';\n" +
                 "        html+='</div>';\n" +
                 "        html+='<div class=\"qbHideoutProgressRow\">';\n" +
                 "        html+='<div class=\"qbHideoutBar\"><div class=\"qbHideoutFill\" style=\"width:'+p+'%\"></div></div>';\n" +
                 "        html+='<div class=\"qbHideoutProgressPercent\">'+p+'%</div>';\n" +
                 "        html+='</div>';\n" +
                 "        html+='</div>';\n" +
                 "      }\n" +
                 "      listEl.innerHTML=html;\n" +
                 "      var rows=listEl.querySelectorAll('[data-area-type]');\n" +
                 "      for(var j=0;j<rows.length;j++){\n" +
                 "        rows[j].addEventListener('click',function(){\n" +
                 "          var t2=parseInt(this.getAttribute('data-area-type')||'0',10)||0;\n" +
                 "          selected=t2;\n" +
                 "          renderList();\n" +
                 "          renderInfo();\n" +
                 "        });\n" +
                 "      }\n" +
                 "    }\n" +
                 "    function renderInfo(){\n" +
                 "      var a=null;\n" +
                 "      for(var i=0;i<areas.length;i++){ if((areas[i]||{}).type===selected){ a=areas[i]; break; } }\n" +
                 "      if(!a){ infoEl.innerHTML='<div class=\"dim\">Select an area.</div>'; return; }\n" +
                 "      var lvl=(typeof a.currentLevel==='number')?a.currentLevel:0;\n" +
                 "      var max=(typeof a.maxLevel==='number')?a.maxLevel:0;\n" +
                 "      var constructing=!!a.isConstructing;\n" +
                 "      var p=Math.round(pct01(a.progress01)*100);\n" +
                 "      var stages=(a.upcomingStages&&a.upcomingStages.length)?a.upcomingStages:(a.nextStage?[a.nextStage]:[]);\n" +
                 "      var html='';\n" +
                 "      html+='<section class=\"qbHideoutDetail active\">';\n" +
                 "      html+='<div class=\"qbHideoutInfoTitle\">';\n" +
                 "      html+='<div class=\"name\">'+esc(a.name||'')+'</div>';\n" +
                 "      html+='<span class=\"qbHideoutChip\">Level '+lvl+' / '+max+'</span>';\n" +
                 "      if(constructing) html+='<span class=\"qbHideoutChip is-constructing\">Currently constructing</span>';\n" +
                 "      html+='</div>';\n" +
                 "      html+='<div class=\"qbHideoutDetailProgress\"><div class=\"qbHideoutBar\"><div class=\"qbHideoutFill\" style=\"width:'+p+'%\"></div></div><div class=\"qbHideoutProgressPercent\">'+p+'%</div></div>';\n" +
                 "      if(a.currentStageDescription){ html+='<div class=\"sub\">'+esc(a.currentStageDescription)+'</div>'; }\n" +
                 "      if(stages.length){\n" +
                 "        html+='<div class=\"qbHideoutStageList\">';\n" +
                 "        for(var si=0;si<stages.length;si++){\n" +
                 "          var st=stages[si]||{};\n" +
                 "          var reqs=(st.requirements)||[];\n" +
                 "          html+='<div class=\"qbHideoutStage\">';\n" +
                 "          html+='<div class=\"qbHideoutStageHdr\"><div class=\"qbHideoutStageTitle\">Upgrade: Level '+(st.level||0)+'</div><span class=\"qbHideoutChip\">'+reqs.length+' requirement'+(reqs.length===1?'':'s')+'</span></div>';\n" +
                 "          if(st.description){ html+='<div class=\"sub\">'+esc(st.description)+'</div>'; }\n" +
                 "          var groups=[{ key:'Area', label:'Upgrades' },{ key:'Item', label:'Items' },{ key:'Other', label:'Other' }];\n" +
                 "          for(var gi=0;gi<groups.length;gi++){\n" +
                 "            var g=groups[gi];\n" +
                 "            var items=[];\n" +
                 "            for(var rj=0;rj<reqs.length;rj++){\n" +
                 "              var rq=reqs[rj]||{};\n" +
                 "              var k=(rq.kind||'').toString();\n" +
                 "              var match=(g.key==='Other') ? (k!=='Area'&&k!=='Item') : (k===g.key);\n" +
                 "              if(match) items.push(rq);\n" +
                 "            }\n" +
                 "            if(!items.length) continue;\n" +
                 "            html+='<div class=\"qbHideoutStageSection\"><div class=\"qbHideoutSectionTitle\">'+g.label+'</div><div class=\"qbHideoutReqs\">';\n" +
                 "            for(var ii=0;ii<items.length;ii++){\n" +
                 "              var rq2=items[ii]||{};\n" +
                 "              var met=!!rq2.isMet;\n" +
                 "              var cur=(typeof rq2.current==='number')?rq2.current:null;\n" +
                 "              var req=(typeof rq2.required==='number')?rq2.required:null;\n" +
                 "              var rhs='';\n" +
                 "              if(cur!==null && req!==null) rhs=cur+'/'+req;\n" +
                 "              var fir=!!rq2.requiresFoundInRaid;\n" +
                 "              html+='<div class=\"qbHideoutReq'+(met?' is-met':'')+'\">';\n" +
                 "              html+='<div class=\"lhs\"><div class=\"kind\">'+esc(rq2.kind||'')+'</div><div class=\"text qbHideoutReqText\">'+esc(rq2.display||'')+(fir?'<span class=\"qbHideoutFirCheck\" title=\"Found in raid required\">✓</span>':'')+'</div></div>';\n" +
                 "              html+='<div class=\"rhs\">'+esc(rhs)+'</div>';\n" +
                 "              html+='</div>';\n" +
                 "            }\n" +
                 "            html+='</div></div>';\n" +
                 "          }\n" +
                 "          html+='</div>';\n" +
                 "        }\n" +
                 "        html+='</div>';\n" +
                 "      } else {\n" +
                 "        html+='<div class=\"dim\">Max level reached.</div>';\n" +
                 "      }\n" +
                 "      html+='</section>';\n" +
                 "      infoEl.innerHTML=html;\n" +
                 "    }\n" +
                 "    renderList();\n" +
                 "    renderInfo();\n" +
                 "  }catch(e){ listEl.innerHTML='<div class=\"dim\">Failed to load.</div>'; }\n" +
                 "}\n" +
                 "initQuestPaneLayout();\n" +
                 "initItemsLayout();\n" +
                 "initHideout();\n" +
                 "document.addEventListener('visibilitychange',function(){ if(document.visibilityState==='visible'){ schedule(0); } });\n" +
                 "schedule(0);\n" +
                 "}());</script>");

        // (Milestone 4) The status poller above is the single source of truth.
    }

    internal static void Render(HtmlWriter w, RenderContext ctx)
        => Render(w);

}
