namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

internal static class QuestBoardLiveStateScript
{
    internal const string Value = """
(function(){
            var root='/questboard';
            var header={ 'Accept':'application/json' };
            var view=(document.body.getAttribute('data-qb-view')||'').toLowerCase();
            var progressTab=(document.body.getAttribute('data-qb-progress-tab')||'').toLowerCase();
            var isProgress=(view==='progress') || !!progressTab;
            var isTableView=(view==='trader'||view==='map'||view==='name');
            var lastQuestStatusById={};
            var lastObjectiveStateById={};
            var lastObjectiveProgressById={};
            var lastTraderInfoById={};
            var lastIndexVersion='';
            var lastStatusVersion='';
            var lastSkillsVersion='';
            var lastHideoutVersion='';
            var lastItemsVersion='';
            var lastItemInventoryStacks=[];
            var itemInventoryLoaded=false;
            var delayMs=10000;
            var auxiliaryDelayMs=30000;
            var maxRetryDelayMs=60000;
            var consecutiveFailures=0;
            var nextSkillsPollAt=0;
            var nextHideoutPollAt=0;
            var nextItemsPollAt=0;
            var timer=null;
            var dom=null;
            var itemsWorkspace=null;
            var initialTableReady=!isTableView;
            var initialRevealQueued=false;

            function esc(s){ return (s||'').toString().replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;').replace(/'/g,'&#39;'); }
            function toArray(nodes){ return nodes ? Array.prototype.slice.call(nodes) : []; }
            function schedule(ms){ if(timer) clearTimeout(timer); timer=setTimeout(tick, ms); }
            function healthyDelay(){ consecutiveFailures=0; return delayMs; }
            function retryDelay(){ consecutiveFailures=Math.min(consecutiveFailures+1,6); var base=Math.min(maxRetryDelayMs,delayMs*Math.pow(2,consecutiveFailures-1)); return base+Math.floor(Math.random()*1000); }
            function pkey(id){ return 'qb:cb:'+id; }
            function restoreCb(id){ var el=document.getElementById(id); if(!el) return null; try{ var v=sessionStorage.getItem(pkey(id)); if(v==='1') el.checked=true; else if(v==='0') el.checked=false; }catch(e){} return el; }
            function bindPersist(id,onChange){ var el=restoreCb(id); if(!el) return; el.addEventListener('change', function(){ try{ sessionStorage.setItem(pkey(id), el.checked?'1':'0'); }catch(e){} if(onChange) onChange(); }); }
            function uiFlag(id, def){ var el=document.getElementById(id); return el ? !!el.checked : def; }
            function setInitialLoadPending(){
              if(!isTableView||initialTableReady) return;
              var surface=document.getElementById('qbInitialLoad');
              var title=document.getElementById('qbInitialLoadTitle');
              var message=document.getElementById('qbInitialLoadMessage');
              var retry=document.getElementById('qbInitialLoadRetry');
              if(surface){ surface.classList.remove('is-error'); surface.setAttribute('role','status'); }
              if(title) title.textContent='Loading quest status';
              if(message) message.textContent='Applying your profile and visibility filters…';
              if(retry) retry.hidden=true;
            }
            function showInitialLoadError(messageText){
              if(!isTableView||initialTableReady) return;
              var surface=document.getElementById('qbInitialLoad');
              var title=document.getElementById('qbInitialLoadTitle');
              var message=document.getElementById('qbInitialLoadMessage');
              var retry=document.getElementById('qbInitialLoadRetry');
              if(surface){ surface.classList.add('is-error'); surface.setAttribute('role','alert'); }
              if(title) title.textContent='Quest status is unavailable';
              if(message) message.textContent=messageText||'The tracker will retry automatically.';
              if(retry) retry.hidden=false;
            }
            function revealInitialTableView(){
              if(!isTableView||initialTableReady||initialRevealQueued) return;
              initialRevealQueued=true;
              var reveal=function(){
                if(initialTableReady) return;
                initialTableReady=true;
                initialRevealQueued=false;
                if(document.body) document.body.classList.remove('qb-prehide');
                var main=document.querySelector('main');
                if(main) main.removeAttribute('aria-busy');
                var surface=document.getElementById('qbInitialLoad');
                if(surface) surface.hidden=true;
              };
              if(window.requestAnimationFrame) window.requestAnimationFrame(reveal);
              else setTimeout(reveal,0);
            }
            function initInitialLoadSurface(){
              if(!isTableView) return;
              var main=document.querySelector('main');
              if(main) main.setAttribute('aria-busy','true');
              var retry=document.getElementById('qbInitialLoadRetry');
              if(retry){ retry.addEventListener('click', function(){ setInitialLoadPending(); schedule(0); }); }
              setInitialLoadPending();
            }
            function createDomCache(){
              var panes=toArray(document.querySelectorAll('[data-qb-quest-pane]')).map(function(pane){
                return {
                  pane:pane,
                  rows:toArray(pane.querySelectorAll('[data-qb-quest-row="1"][data-quest-id], [data-qb-quest-row="1"][data-quest-ids]')),
                  details:toArray(pane.querySelectorAll('[data-qb-quest-detail="1"][data-quest-id], [data-qb-quest-detail="1"][data-quest-ids]'))
                };
              });
              return {
                profileName:document.getElementById('qbProfileName'),
                profileMeta:document.getElementById('qbProfileMeta'),
                profileSide:document.getElementById('qbProfileSide'),
                profileLevel:document.getElementById('qbProfileLevel'),
                btrFamilyNodes:toArray(document.querySelectorAll('[data-qb-btr-family-key]')),
                questStatusNodes:toArray(document.querySelectorAll('.qbQuestStatusLabel[data-quest-id], .qbQuestStatusLabel[data-quest-ids], .qbQuestPaneDetailStatus[data-quest-id], .qbQuestPaneDetailStatus[data-quest-ids]')),
                graphStatusBadges:toArray(document.querySelectorAll('.graphStatusBadge[data-quest-id], .graphStatusBadge[data-quest-ids]')),
                questStatusDots:toArray(document.querySelectorAll('.qbQuestStatusDot[data-quest-id], .qbQuestStatusDot[data-quest-ids]')),
                questNodes:toArray(document.querySelectorAll('tr[data-quest-id], tr[data-quest-ids], .qbQuestPaneRow[data-quest-id], .qbQuestPaneRow[data-quest-ids], .qbQuestPaneDetail[data-quest-id], .qbQuestPaneDetail[data-quest-ids]')),
                panes:panes,
                objectiveStateEls:toArray(document.querySelectorAll('.qbObjState')),
                traderLoyaltyEls:toArray(document.querySelectorAll('[data-qb-trader-loyalty]')),
                progressQuestCards:toArray(document.querySelectorAll('[data-qb-progress-quest]')),
                progressUnlockCards:toArray(document.querySelectorAll('[data-qb-unlock-quest]')),
                itemObjectiveRows:toArray(document.querySelectorAll('[data-qb-item-objective-progress]')),
                itemRows:toArray(document.querySelectorAll('[data-qb-item-group]')),
                itemDetails:toArray(document.querySelectorAll('[data-qb-item-detail]')),
                gunsmithRows:toArray(document.querySelectorAll('[data-qb-gunsmith-quest]')),
                gunsmithDetails:toArray(document.querySelectorAll('[data-qb-gunsmith-detail]'))
              };
            }
            function getDom(){ if(!dom) dom=createDomCache(); return dom; }
            function setProfileLabel(p){
              var cache=getDom();
              var n=cache.profileName;
              var m=cache.profileMeta;
              var s=cache.profileSide;
              var l=cache.profileLevel;
              if(!n||!m||!s||!l) return;
              if(!p){ n.textContent='—'; s.textContent='—'; l.textContent='Lvl —'; m.textContent='Active profile'; return; }
              n.textContent=(p.nickname||'—').toString();
              s.textContent=((p.side||'Unknown').toString()).toUpperCase();
              l.textContent='Lvl '+(typeof p.level==='number' ? p.level : (parseInt(p.level||'0',10)||0));
              m.textContent='Active profile';
            }
            function glyph(s){ return s===0?'✓':(s===1?'◐':'✕'); }
            function objClass(s){ return s===0?'is-complete':(s===1?'is-inprogress':'is-unknown'); }
            function questStatusText(status){
              switch(status){
                case 4: return 'Complete';
                case 5:
                case 6:
                case 7:
                case 8: return 'Failed';
                case 2: return 'In Progress';
                case 3: return 'Ready';
                case 1:
                case 9: return 'Available';
                default: return 'Locked';
              }
            }
            function questStatusClass(status){
              switch(status){
                case 4: return 'is-status-complete';
                case 2:
                case 3: return 'is-status-active';
                case 5:
                case 6:
                case 7:
                case 8: return 'is-status-failed';
                default: return 'is-status-inactive';
              }
            }
            function getQuestIdsFromNode(node){
              if(!node) return [];
              var ids=((node.getAttribute('data-quest-ids')||'').toString()).split(',').filter(Boolean);
              if(ids.length) return ids;
              var qid=(node.getAttribute('data-quest-id')||'').toString();
              return qid?[qid]:[];
            }
            function aggregateQuestStatus(ids){
              if(!ids||!ids.length) return 0;
              var hasAvailable=0, failed=0, inProgress=0, ready=0, complete=0;
              for(var i=0;i<ids.length;i++){
                var status=lastQuestStatusById[ids[i]];
                if(typeof status!=='number') status=0;
                if(status===4) complete=4;
                else if(status===3) ready=3;
                else if(status===2) inProgress=2;
                else if(status===5||status===6||status===7||status===8) failed=status;
                else if(status===1||status===9) hasAvailable=status;
              }
              if(complete) return complete;
              if(ready) return ready;
              if(inProgress) return inProgress;
              if(failed) return failed;
              if(hasAvailable) return hasAvailable;
              return 0;
            }
            function resolutionRank(status){
              switch(status){
                case 2: return 60;
                case 3: return 50;
                case 4: return 40;
                case 5:
                case 6:
                case 7:
                case 8: return 30;
                case 1:
                case 9: return 20;
                default: return 0;
              }
            }
            function chooseResolvedFamilyQuestId(ids){
              if(!ids||!ids.length) return '';
              var bestId='';
              var bestRank=0;
              var positiveCount=0;
              var ambiguous=false;
              for(var i=0;i<ids.length;i++){
                var id=ids[i];
                var status=lastQuestStatusById[id];
                if(typeof status!=='number') status=0;
                if(status>0) positiveCount++;
                var rank=resolutionRank(status);
                if(rank>bestRank){
                  bestRank=rank;
                  bestId=id;
                  ambiguous=false;
                } else if(rank>0 && rank===bestRank){
                  ambiguous=true;
                }
              }
              if(bestRank>=30 && !ambiguous) return bestId;
              if(positiveCount===1) return bestId;
              return '';
            }
            function isQuestNodeHidden(node){
              return !!(node && (node.classList.contains('qbHidden') || node.classList.contains('qbFamilyHidden')));
            }
            function applyBtrDriverQuestFamilies(){
              var nodes=getDom().btrFamilyNodes;
              var families={};
              for(var i=0;i<nodes.length;i++){
                var node=nodes[i];
                var key=(node.getAttribute('data-qb-btr-family-key')||'').toString();
                if(!key) continue;
                var role=(node.getAttribute('data-qb-btr-family-role')||'').toString();
                if(!families[key]) families[key]={ summaries:[], members:[], ids:[] };
                if(role==='summary') families[key].summaries.push(node);
                else if(role==='member') families[key].members.push(node);
                var ids=getQuestIdsFromNode(node);
                for(var j=0;j<ids.length;j++) if(families[key].ids.indexOf(ids[j])<0) families[key].ids.push(ids[j]);
              }
              for(var famKey in families){
                if(!Object.prototype.hasOwnProperty.call(families, famKey)) continue;
                var fam=families[famKey];
                var resolvedId=chooseResolvedFamilyQuestId(fam.ids);
                if(resolvedId){
                  for(var s=0;s<fam.summaries.length;s++) fam.summaries[s].classList.add('qbFamilyHidden');
                  for(var m=0;m<fam.members.length;m++){
                    var member=fam.members[m];
                    member.classList.toggle('qbFamilyHidden', (member.getAttribute('data-quest-id')||'').toString()!==resolvedId);
                  }
                } else {
                  for(var s2=0;s2<fam.summaries.length;s2++) fam.summaries[s2].classList.remove('qbFamilyHidden');
                  for(var m2=0;m2<fam.members.length;m2++) fam.members[m2].classList.add('qbFamilyHidden');
                }
              }
            }
            function applyQuestStatusBadges(){
              var cache=getDom();
              var nodes=cache.questStatusNodes;
              for(var i=0;i<nodes.length;i++){
                var node=nodes[i];
                var status=aggregateQuestStatus(getQuestIdsFromNode(node));
                node.textContent=questStatusText(status);
                node.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');
                node.classList.add(questStatusClass(status));
              }
              var graphBadges=cache.graphStatusBadges;
              for(var g=0;g<graphBadges.length;g++){
                var badge=graphBadges[g];
                var statusG=aggregateQuestStatus(getQuestIdsFromNode(badge));
                badge.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');
                badge.classList.add(questStatusClass(statusG));
                var textEl=badge.querySelector('.graphStatusBadgeText');
                if(textEl) textEl.textContent=questStatusText(statusG);
              }
              var dots=cache.questStatusDots;
              for(var j=0;j<dots.length;j++){
                var dot=dots[j];
                var status2=aggregateQuestStatus(getQuestIdsFromNode(dot));
                dot.classList.remove('is-status-complete','is-status-active','is-status-inactive','is-status-failed');
                dot.classList.add(questStatusClass(status2));
              }
            }
            function shouldHideQuest(status){
              if(uiFlag('qbHideCompleted', true) && status===4) return true;
              if(uiFlag('qbHideLocked', true) && (status===0 || status===1 || status===9)) return true;
              return false;
            }
            function applyQuestVisibility(){
              if(isProgress) return;
              var nodes=getDom().questNodes;
              for(var i=0;i<nodes.length;i++){
                var node=nodes[i];
                var ids=getQuestIdsFromNode(node);
                if(node.classList.contains('qbQuestPaneDetail') && node.closest('.qbGraphPane')){ node.classList.remove('qbHidden'); continue; }
                if(!ids.length){ node.classList.remove('qbHidden'); continue; }
                var status=aggregateQuestStatus(ids);
                node.classList.toggle('qbHidden', shouldHideQuest(status));
              }
              ensureQuestPane();
            }
            function ensureQuestPane(){
              var panes=getDom().panes;
              for(var p=0;p<panes.length;p++){
                var paneEntry=panes[p];
                var pane=paneEntry.pane;
                var rows=paneEntry.rows;
                var details=paneEntry.details;
                var active=(pane.getAttribute('data-qb-active-pane-key')||'').toString();
                var visibleActive=null;
                for(var i=0;i<rows.length;i++){
                  var key=(rows[i].getAttribute('data-qb-pane-key')||rows[i].getAttribute('data-quest-id')||'').toString();
                  if(!isQuestNodeHidden(rows[i]) && key===active){ visibleActive=key; break; }
                }
                if(!visibleActive){
                  for(var j=0;j<rows.length;j++){
                    if(!isQuestNodeHidden(rows[j])){ visibleActive=(rows[j].getAttribute('data-qb-pane-key')||rows[j].getAttribute('data-quest-id')||'').toString(); break; }
                  }
                }
                pane.setAttribute('data-qb-active-pane-key', visibleActive||'');
                for(var r=0;r<rows.length;r++){
                  var rk=(rows[r].getAttribute('data-qb-pane-key')||rows[r].getAttribute('data-quest-id')||'').toString();
                  rows[r].classList.toggle('active', !!visibleActive && rk===visibleActive && !isQuestNodeHidden(rows[r]));
                }
                for(var d=0; d<details.length; d++){
                  var dk=(details[d].getAttribute('data-qb-pane-key')||details[d].getAttribute('data-quest-id')||'').toString();
                  details[d].classList.toggle('active', !!visibleActive && dk===visibleActive && !isQuestNodeHidden(details[d]));
                }
              }
            }
            function prefersReducedMotion(){
              return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
            }
            function isQuestPaneStacked(){
              return !!(window.matchMedia && window.matchMedia('(max-width: 900px)').matches);
            }
            function revealQuestPaneSelection(pane,row){
              if(!pane) return;
              var isGraphPane=pane.classList.contains('qbGraphPane');
              var infoInner=pane.querySelector('.qbQuestPaneInfoInner');
              if(infoInner){
                if(typeof infoInner.scrollTo==='function') infoInner.scrollTo({ top:0, behavior:'auto' });
                else infoInner.scrollTop=0;
              }
              if(!isGraphPane && row && row.scrollIntoView){
                row.scrollIntoView({ block:'nearest', inline:'nearest', behavior:'auto' });
              }
              if(isGraphPane) return;
              if(!isQuestPaneStacked()) return;
              var activeDetail=pane.querySelector('[data-qb-quest-detail="1"].active');
              if(activeDetail && activeDetail.scrollIntoView){
                activeDetail.scrollIntoView({ block:'start', behavior: prefersReducedMotion() ? 'auto' : 'smooth' });
              }
            }
            function initQuestPaneLayout(){
              var panes=getDom().panes;
              for(var p=0;p<panes.length;p++){
                (function(paneEntry){
                  var pane=paneEntry.pane;
                  var rows=paneEntry.rows;
                  for(var i=0;i<rows.length;i++){
                    rows[i].addEventListener('click', function(ev){
                      if(ev && ev.target && ev.target.closest && ev.target.closest('.qbQuestLink')) return;
                      var key=(this.getAttribute('data-qb-pane-key')||this.getAttribute('data-quest-id')||'').toString();
                      pane.setAttribute('data-qb-active-pane-key', key);
                      ensureQuestPane();
                      revealQuestPaneSelection(pane, this);
                    });
                    rows[i].addEventListener('keydown', function(ev){
                      if(!ev) return;
                      var keyName=(ev.key||'').toString();
                      if(keyName!=='Enter' && keyName!==' ' && keyName!=='Spacebar') return;
                      if(ev.target && ev.target.closest && ev.target.closest('.qbQuestLink')) return;
                      ev.preventDefault();
                      var key=(this.getAttribute('data-qb-pane-key')||this.getAttribute('data-quest-id')||'').toString();
                      pane.setAttribute('data-qb-active-pane-key', key);
                      ensureQuestPane();
                      revealQuestPaneSelection(pane, this);
                    });
                  }
                })(panes[p]);
              }
              ensureQuestPane();
            }
            function applyTraderInfo(traders){
              var map={};
              traders=traders||[];
              for(var i=0;i<traders.length;i++){
                var t=traders[i]||{}; var id=(t.traderId||'').toString(); if(id) map[id]=t;
              }
              lastTraderInfoById=map;
              var labels=getDom().traderLoyaltyEls;
              for(var j=0;j<labels.length;j++){
                var el=labels[j]; var id2=(el.getAttribute('data-trader-id')||'').toString(); var info=map[id2];
                var lvl=parseInt(info&&info.loyaltyLevel,10);
                var roman=lvl===1?'I':lvl===2?'II':lvl===3?'III':'';
                var isMax=lvl>=4;
                el.textContent=isMax?'♛':roman?'LL'+roman:'LL—';
                el.classList.toggle('is-max',isMax);
                el.setAttribute('aria-label',isMax?'Loyalty level 4':roman?'Loyalty level '+lvl:'Loyalty level unavailable');
                el.title=isMax?'Loyalty level 4':roman?'Loyalty level '+lvl:'';
              }
            }
            function parseProgress(value){
              if(!value) return { current:0, required:0, percent:0 };
              var parts=value.split('/');
              return { current:parseInt(parts[0]||'0',10)||0, required:parseInt(parts[1]||'0',10)||0, percent:parseInt(parts[2]||'0',10)||0 };
            }
            function applyProgressQuestStats(){
              if(!isProgress || progressTab!=='quests') return;
              var cards=getDom().progressQuestCards;
              for(var i=0;i<cards.length;i++){
                var card=cards[i];
                var ids=((card.getAttribute('data-quest-ids')||'').toString()).split(',').filter(Boolean);
                var total=parseInt(card.getAttribute('data-quest-count')||ids.length||0,10)||0;
                var done=0;
                for(var j=0;j<ids.length;j++){ if(lastQuestStatusById[ids[j]]===4) done++; }
                var pct=total>0?Math.round((done/total)*100):0;
                var fill=card.querySelector('.qbProgressBarFill'); if(fill) fill.style.width=pct+'%';
                var bar=card.querySelector('.qbProgressBar'); if(bar) bar.setAttribute('aria-valuenow', pct.toString());
                var pctEl=card.querySelector('[data-qb-progress-percent]'); if(pctEl) pctEl.textContent=pct+'%';
                var countEl=card.querySelector('[data-qb-progress-count]'); if(countEl) countEl.textContent=done+'/'+total;
                card.classList.toggle('qbProgressLocked', card.getAttribute('data-qb-unlock-complete')==='0');
              }
            }
            function applyProgressUnlockStats(){
              if(!isProgress || progressTab!=='quests') return;
              var cards=getDom().progressUnlockCards;
              for(var i=0;i<cards.length;i++){
                var card=cards[i];
                var ids=((card.getAttribute('data-unlock-quest-ids')||'').toString()).split(',').filter(Boolean);
                var total=parseInt(card.getAttribute('data-unlock-count')||ids.length||0,10)||0;
                var done=0;
                for(var j=0;j<ids.length;j++){ if(lastQuestStatusById[ids[j]]===4) done++; }
                var pct=total>0?Math.round((done/total)*100):0;
                var fill=card.querySelector('.qbProgressUnlockFill'); if(fill) fill.style.width=pct+'%';
                var bar=card.querySelector('.qbProgressUnlockBar'); if(bar) bar.setAttribute('aria-valuenow', pct.toString());
                var pctEl=card.querySelector('[data-qb-unlock-percent]'); if(pctEl) pctEl.textContent=pct+'%';
                var countEl=card.querySelector('[data-qb-unlock-count]'); if(countEl) countEl.textContent=done+'/'+total;
                card.setAttribute('data-qb-unlock-complete', (total>0 && done>=total) ? '1' : '0');
                card.classList.toggle('qbProgressLocked', total>0 && done<total);
              }
            }
            function applyGunsmithStats(){
              if(!isProgress || progressTab!=='gunsmith') return;
              var cache=getDom();
              var rows=cache.gunsmithRows;
              for(var i=0;i<rows.length;i++){
                var row=rows[i];
                var questId=(row.getAttribute('data-quest-id')||'').toString();
                var isComplete=lastQuestStatusById[questId]===4;
                row.classList.toggle('is-complete', isComplete);
              }
              var details=cache.gunsmithDetails;
              for(var d=0;d<details.length;d++){
                var detail=details[d];
                var objectiveIds=((detail.getAttribute('data-objective-ids')||'').toString()).split(',').filter(Boolean);
                var objectiveComplete=0;
                for(var j=0;j<objectiveIds.length;j++){ if(lastObjectiveStateById[objectiveIds[j]]===0) objectiveComplete++; }
                var objectiveSummary=detail.querySelector('[data-qb-gunsmith-objective-summary]');
                if(objectiveSummary) objectiveSummary.textContent=objectiveComplete+' / '+objectiveIds.length+' complete';
              }
            }
            function applyProgressItemStats(){
              if(!isProgress || progressTab!=='items') return;
              var cache=getDom();
              var rows=cache.itemObjectiveRows;
              for(var i=0;i<rows.length;i++){
                var row=rows[i]; var oid=(row.getAttribute('data-objective-id')||'').toString();
                var pr=parseProgress(lastObjectiveProgressById[oid]);
                var fill=row.querySelector('.qbItemProgressFill'); if(fill) fill.style.width=pr.percent+'%';
                var bar=row.querySelector('.qbItemProgressBar'); if(bar) bar.setAttribute('aria-valuenow', pr.percent.toString());
                var pctEl=row.querySelector('[data-qb-item-objective-percent]'); if(pctEl) pctEl.textContent=pr.percent+'%';
                var cntEl=row.querySelector('[data-qb-item-objective-count]'); if(cntEl) cntEl.textContent=(pr.required>0?pr.current+'/'+pr.required:'—');
              }
              if(itemsWorkspace) itemsWorkspace.refresh();
            }
            function initItemsLayout(){
              if(!isProgress || progressTab!=='items') return;
              var cache=getDom();
              var rows=cache.itemRows;
              var details=cache.itemDetails;
              if(!rows.length) return;
              var groupsEl=document.getElementById('qbItemsGroups');
              var scopeEl=document.getElementById('qbItemsScope');
              var questsSourceEl=document.getElementById('qbItemsSourceQuests');
              var hideoutSourceEl=document.getElementById('qbItemsSourceHideout');
              var firEl=document.getElementById('qbItemsFirFilter');
              var sortEl=document.getElementById('qbItemsSort');
              var neededEl=document.getElementById('qbItemsNeededOnly');
              var emptyEl=document.getElementById('qbItemsFilterEmpty');
              var activeKey=(rows[0].getAttribute('data-qb-item-group')||'').toString();
              var allocationByKey={};
              var allocationReady=false;
              var detailsByKey={};
              for(var detailIndex=0;detailIndex<details.length;detailIndex++){
                detailsByKey[(details[detailIndex].getAttribute('data-qb-item-detail')||'').toString()]=details[detailIndex];
              }
              function fmt(value){ var n=Number(value)||0; try{return n.toLocaleString();}catch(e){return n.toString();} }
              function readSaved(key, fallback){ try{return sessionStorage.getItem('qb:items:'+key)||fallback;}catch(e){return fallback;} }
              function save(key, value){ try{sessionStorage.setItem('qb:items:'+key,value);}catch(e){} }
              function restoreSelect(el,key){ if(!el) return; var value=readSaved(key,''); if(value){ for(var i=0;i<el.options.length;i++){ if(el.options[i].value===value && !el.options[i].disabled){ el.value=value; break; } } } }
              restoreSelect(sortEl,'sort');
              if(scopeEl) scopeEl.checked=readSaved('scope','0')==='1';
              if(questsSourceEl) questsSourceEl.checked=readSaved('source-quests','1')!=='0';
              if(hideoutSourceEl) hideoutSourceEl.checked=readSaved('source-hideout','1')!=='0';
              if(questsSourceEl&&hideoutSourceEl&&!questsSourceEl.checked&&!hideoutSourceEl.checked) questsSourceEl.checked=true;
              if(firEl) firEl.checked=readSaved('fir','0')==='1';
              if(neededEl) neededEl.checked=readSaved('needed','0')==='1';
              function ensureQuestSourceForCollector(){
                if(!scopeEl||!scopeEl.checked||!questsSourceEl||questsSourceEl.checked) return;
                questsSourceEl.checked=true;
                if(hideoutSourceEl&&hideoutSourceEl.checked) hideoutSourceEl.checked=false;
                save('source-quests','1');
                save('source-hideout',hideoutSourceEl&&hideoutSourceEl.checked?'1':'0');
              }
              ensureQuestSourceForCollector();
              function scope(){ return scopeEl&&scopeEl.checked ? 'collector' : 'all'; }
              function sourceEnabled(source){ return source==='hideout' ? !!(hideoutSourceEl&&hideoutSourceEl.checked) : !!(questsSourceEl&&questsSourceEl.checked); }
              function attrNumber(node,name){ return parseInt(node.getAttribute(name)||'0',10)||0; }
              function attrNullableNumber(node,name){
                var raw=node.getAttribute(name); if(raw===null||raw==='') return null;
                var value=Number(raw); return Number.isFinite(value)?value:null;
              }
              function outstandingFor(node){
                var key=(node.getAttribute('data-qb-item-group')||node.getAttribute('data-qb-item-detail')||'').toString();
                var detail=detailsByKey[key]||node;
                var usageRows=detail.querySelectorAll('[data-qb-item-usage]');
                var collectorOnly=scope()==='collector';
                var totals={
                  required:0,handInRequired:0,progressCredit:0,soon:0,handedIn:0,
                  fir:{required:0,handInRequired:0,progressCredit:0},
                  standard:{required:0,handInRequired:0,progressCredit:0}
                };
                for(var i=0;i<usageRows.length;i++){
                  var usage=usageRows[i];
                  var source=(usage.getAttribute('data-qb-item-source')||'quest').toString();
                  var quantity=attrNumber(usage,'data-qb-item-quantity');
                  var questId=(usage.getAttribute('data-qb-item-quest-id')||'').toString();
                  var objectiveId=(usage.getAttribute('data-qb-item-objective-id')||'').toString();
                  var objectiveType=(usage.getAttribute('data-qb-item-objective-type')||'').toString();
                  var progressKnown=Object.prototype.hasOwnProperty.call(lastObjectiveProgressById,objectiveId);
                  var progress=parseProgress(lastObjectiveProgressById[objectiveId]);
                  var outstanding=quantity;
                  if(window.QbItemsAllocation){
                    outstanding=window.QbItemsAllocation.outstanding(
                      quantity,
                      lastQuestStatusById[questId],
                      lastObjectiveStateById[objectiveId],
                      progress.current,
                      progressKnown,
                      objectiveType);
                  }
                  var outstandingEl=usage.querySelector('[data-qb-item-usage-outstanding]');
                  if(outstandingEl) outstandingEl.textContent=fmt(outstanding);
                  var included=sourceEnabled(source)&&(!collectorOnly||usage.getAttribute('data-qb-item-collector')==='1');
                  if(included){
                    var bucket=usage.getAttribute('data-qb-item-fir')==='1'?totals.fir:totals.standard;
                    totals.required+=outstanding;
                    bucket.required+=outstanding;
                    var isHandIn=window.QbItemsAllocation&&window.QbItemsAllocation.isHandIn(objectiveType);
                    if(isHandIn){ totals.handInRequired+=outstanding; bucket.handInRequired+=outstanding; totals.handedIn+=Math.max(0,quantity-outstanding); }
                    else if(window.QbItemsAllocation){
                      var credit=window.QbItemsAllocation.progressCredit(
                        quantity,
                        lastQuestStatusById[questId],
                        lastObjectiveStateById[objectiveId],
                        progress.current,
                        progressKnown,
                        objectiveType);
                      totals.progressCredit+=credit;
                      bucket.progressCredit+=credit;
                    }
                    var questSoon=source==='quest'&&soonQuestIds[questId]===true;
                    var hideoutSoon=source==='hideout'&&usage.getAttribute('data-qb-item-soon')==='1';
                    if(questSoon||hideoutSoon) totals.soon+=outstanding;
                  }
                }
                return totals;
              }
              var soonQuestIds={};
              function computeSoonQuestIds(){
                soonQuestIds={};
                var planNodes=document.querySelectorAll('[data-qb-item-plan-quest]');
                var nodes={}; var dependents={};
                for(var i=0;i<planNodes.length;i++){
                  var plan=planNodes[i]; var id=(plan.getAttribute('data-qb-item-plan-quest')||'').toString(); if(!id)continue;
                  var trader=(plan.getAttribute('data-qb-item-plan-trader')||'').toString();
                  var prereqs=((plan.getAttribute('data-qb-item-plan-prerequisites')||'').toString()).split(',').filter(Boolean);
                  nodes[id]={id:id,trader:trader,prereqs:prereqs}; if(!dependents[id])dependents[id]=[];
                }
                Object.keys(nodes).forEach(function(id){
                  var node=nodes[id];
                  for(var p=0;p<node.prereqs.length;p++){
                    var parent=nodes[node.prereqs[p]];
                    if(parent&&parent.trader===node.trader){ if(!dependents[parent.id])dependents[parent.id]=[]; dependents[parent.id].push(id); }
                  }
                });
                var queue=[];
                Object.keys(nodes).forEach(function(id){
                  if(lastQuestStatusById[id]===4)return;
                  var prereqs=nodes[id].prereqs; var ready=true;
                  for(var p=0;p<prereqs.length;p++){ if(nodes[prereqs[p]]&&lastQuestStatusById[prereqs[p]]!==4){ready=false;break;} }
                  if(ready)queue.push({id:id,depth:0});
                });
                var seenDepth={};
                while(queue.length){
                  var current=queue.shift(); if(current.depth>2)continue;
                  if(typeof seenDepth[current.id]==='number'&&seenDepth[current.id]<=current.depth)continue;
                  seenDepth[current.id]=current.depth; soonQuestIds[current.id]=true;
                  var children=dependents[current.id]||[];
                  for(var c=0;c<children.length;c++){ if(lastQuestStatusById[children[c]]!==4)queue.push({id:children[c],depth:current.depth+1}); }
                }
              }
              function recomputeAllocation(){
                allocationReady=false;
                allocationByKey={};
                if(!itemInventoryLoaded||!window.QbItemsAllocation) return;
                var requirements=[];
                var collectorOnly=scope()==='collector';
                for(var i=0;i<rows.length;i++){
                  var row=rows[i];
                  if(collectorOnly&&row.getAttribute('data-qb-item-collector')!=='1') continue;
                  var outstanding=outstandingFor(row);
                  var baseKey=(row.getAttribute('data-qb-item-group')||'').toString();
                  var baseRequirement={
                    order:i*2,
                    templateIds:((row.getAttribute('data-qb-item-template-ids')||'').toString()).split(',').filter(Boolean),
                    dogtagLevel:attrNullableNumber(row,'data-qb-item-dogtag-level'),
                    minDurability:attrNullableNumber(row,'data-qb-item-min-durability'),
                    maxDurability:attrNullableNumber(row,'data-qb-item-max-durability'),
                    isEncoded:row.getAttribute('data-qb-item-encoded')==='1'
                  };
                  if(outstanding.fir.required>0) requirements.push(Object.assign({},baseRequirement,{key:baseKey+'|fir',required:outstanding.fir.required,handInRequired:outstanding.fir.handInRequired,progressCredit:outstanding.fir.progressCredit,foundInRaid:true}));
                  if(outstanding.standard.required>0) requirements.push(Object.assign({},baseRequirement,{key:baseKey+'|standard',order:(i*2)+1,required:outstanding.standard.required,handInRequired:outstanding.standard.handInRequired,progressCredit:outstanding.standard.progressCredit,foundInRaid:false}));
                }
                allocationByKey=window.QbItemsAllocation.allocate(requirements,lastItemInventoryStacks);
                allocationReady=true;
              }
              function inventoryFor(node){
                var key=(node.getAttribute('data-qb-item-group')||node.getAttribute('data-qb-item-detail')||'').toString();
                var outstanding=outstandingFor(node);
                var fir=allocationByKey[key+'|fir']||null;
                var standard=allocationByKey[key+'|standard']||null;
                var matchingOwned=0; var matchingFir=0;
                if(itemInventoryLoaded&&window.QbItemsAllocation){
                  var matchRequirement={
                    templateIds:((node.getAttribute('data-qb-item-template-ids')||'').toString()).split(',').filter(Boolean),
                    dogtagLevel:attrNullableNumber(node,'data-qb-item-dogtag-level'),
                    minDurability:attrNullableNumber(node,'data-qb-item-min-durability'),
                    maxDurability:attrNullableNumber(node,'data-qb-item-max-durability'),
                    isEncoded:node.getAttribute('data-qb-item-encoded')==='1'
                  };
                  for(var inventoryIndex=0;inventoryIndex<lastItemInventoryStacks.length;inventoryIndex++){
                    var stack=lastItemInventoryStacks[inventoryIndex];
                    if(!window.QbItemsAllocation.matchesQualifiers(matchRequirement,stack))continue;
                    matchingOwned+=Math.max(0,Number(stack.count)||0);
                    if(stack.foundInRaid===true)matchingFir+=Math.max(0,Number(stack.count)||0);
                  }
                }
                var result={
                  required:outstanding.required,
                  owned:matchingOwned,
                  foundInRaid:matchingFir,
                  allocated:(fir?fir.allocated:0)+(standard?standard.allocated:0),
                  remaining:(fir?fir.remaining:outstanding.fir.required)+(standard?standard.remaining:outstanding.standard.required),
                  soon:outstanding.soon,
                  handedIn:outstanding.handedIn,
                  firRequired:outstanding.fir.required
                };
                result.percent=result.required>0?Math.min(100,Math.round(((result.required-result.remaining)/result.required)*100)):100;
                return result;
              }
              function updateInventoryNode(node){
                var inv=inventoryFor(node);
                var requiredEls=node.querySelectorAll('[data-qb-item-required], [data-qb-item-metric="required"]');
                for(var i=0;i<requiredEls.length;i++) requiredEls[i].textContent=fmt(inv.required);
                var ownedEls=node.querySelectorAll('[data-qb-item-owned], [data-qb-item-metric="owned"]');
                for(var j=0;j<ownedEls.length;j++) ownedEls[j].textContent=allocationReady?fmt(inv.owned):'—';
                var allocatedEls=node.querySelectorAll('[data-qb-item-allocated], [data-qb-item-metric="allocated"]');
                for(var a=0;a<allocatedEls.length;a++) allocatedEls[a].textContent=allocationReady?fmt(inv.allocated):'—';
                var remainingEls=node.querySelectorAll('[data-qb-item-remaining], [data-qb-item-metric="remaining"]');
                for(var m=0;m<remainingEls.length;m++) remainingEls[m].textContent=allocationReady?fmt(inv.remaining):'—';
                var fills=node.querySelectorAll('[data-qb-item-inventory-fill]');
                for(var f=0;f<fills.length;f++){ fills[f].style.width=(allocationReady?inv.percent:0)+'%'; var bar=fills[f].parentNode; if(bar) bar.setAttribute('aria-valuenow',(allocationReady?inv.percent:0).toString()); }
                var percents=node.querySelectorAll('[data-qb-item-inventory-percent]');
                for(var p=0;p<percents.length;p++) percents[p].textContent=(allocationReady?inv.percent:0)+'%';
                var soonEls=node.querySelectorAll('[data-qb-item-metric="soon"]');
                for(var s=0;s<soonEls.length;s++) soonEls[s].textContent=fmt(inv.soon);
                var handedInEls=node.querySelectorAll('[data-qb-item-metric="handed-in"]');
                for(var h=0;h<handedInEls.length;h++) handedInEls[h].textContent=fmt(inv.handedIn);
                var firIndicators=node.querySelectorAll('[data-qb-item-fir-indicator]');
                for(var fi=0;fi<firIndicators.length;fi++) firIndicators[fi].classList.toggle('qbHidden',inv.firRequired<=0);
                node.classList.toggle('is-ready',allocationReady&&inv.remaining===0);
                node.setAttribute('data-qb-item-current-remaining',inv.remaining.toString());
                return inv;
              }
              function setActive(key){
                activeKey=key;
                for(var i=0;i<rows.length;i++){ var row=rows[i]; var active=!row.classList.contains('qbHidden')&&(row.getAttribute('data-qb-item-group')||'')===key; row.classList.toggle('active',active); row.setAttribute('aria-selected',active?'true':'false'); row.tabIndex=active?0:-1; }
                for(var j=0;j<details.length;j++){ var detail=details[j]; detail.classList.toggle('active',(detail.getAttribute('data-qb-item-detail')||'')===key); }
              }
              function moveItemFocus(row,keyName){
                var visible=[];
                for(var i=0;i<rows.length;i++) if(!rows[i].classList.contains('qbHidden')) visible.push(rows[i]);
                if(!visible.length) return;
                var index=visible.indexOf(row); if(index<0) index=0;
                if(keyName==='Home') index=0;
                else if(keyName==='End') index=visible.length-1;
                else if(keyName==='ArrowDown') index=Math.min(visible.length-1,index+1);
                else if(keyName==='ArrowUp') index=Math.max(0,index-1);
                var target=visible[index];
                setActive((target.getAttribute('data-qb-item-group')||'').toString());
                if(target.focus) target.focus();
              }
              function updateDetailScope(detail){
                var collectorOnly=scope()==='collector';
                var usageRows=detail.querySelectorAll('[data-qb-item-usage]'); var visibleUsage=0;
                for(var i=0;i<usageRows.length;i++){ var source=(usageRows[i].getAttribute('data-qb-item-source')||'quest').toString(); var show=sourceEnabled(source)&&(!collectorOnly||usageRows[i].getAttribute('data-qb-item-collector')==='1'); usageRows[i].classList.toggle('qbHidden',!show); if(show) visibleUsage++; }
                var usageEmpty=detail.querySelector('[data-qb-item-usage-empty]'); if(usageEmpty) usageEmpty.classList.toggle('qbHidden',visibleUsage>0);
              }
              function hasIncludedUsage(row){
                var key=(row.getAttribute('data-qb-item-group')||'').toString(); var detail=detailsByKey[key]; if(!detail)return false;
                var usages=detail.querySelectorAll('[data-qb-item-usage]'); var collectorOnly=scope()==='collector';
                for(var i=0;i<usages.length;i++){ var source=(usages[i].getAttribute('data-qb-item-source')||'quest').toString(); if(sourceEnabled(source)&&(!collectorOnly||usages[i].getAttribute('data-qb-item-collector')==='1'))return true; }
                return false;
              }
              function applyFilters(){
                computeSoonQuestIds();
                recomputeAllocation();
                var selectedScope=scope(); var firOnly=firEl?firEl.checked:false; var neededOnly=neededEl?neededEl.checked:false;
                var visible=[];
                for(var i=0;i<rows.length;i++){
                  var row=rows[i]; var inv=updateInventoryNode(row);
                  var show=hasIncludedUsage(row)
                    &&(!firOnly||inv.firRequired>0)
                    &&(!neededOnly||!allocationReady||inv.remaining>0);
                  row.classList.toggle('qbHidden',!show);
                  if(show) visible.push(row);
                }
                var sortValue=sortEl?sortEl.value:'remaining';
                visible.sort(function(a,b){
                  if(sortValue==='name') return (a.getAttribute('data-qb-item-name')||'').localeCompare(b.getAttribute('data-qb-item-name')||'');
                  if(sortValue==='quests'){
                    var aq=attrNumber(a,selectedScope==='collector'?'data-qb-item-usages-collector':'data-qb-item-usages-all'); var bq=attrNumber(b,selectedScope==='collector'?'data-qb-item-usages-collector':'data-qb-item-usages-all');
                    if(aq!==bq) return bq-aq;
                  } else {
                    var ar=attrNumber(a,'data-qb-item-current-remaining'); var br=attrNumber(b,'data-qb-item-current-remaining'); if(ar!==br) return br-ar;
                  }
                  return (a.getAttribute('data-qb-item-name')||'').localeCompare(b.getAttribute('data-qb-item-name')||'');
                });
                var currencyRows=groupsEl?groupsEl.querySelector('[data-qb-items-category-rows="currency"]'):null;
                var itemRows=groupsEl?groupsEl.querySelector('[data-qb-items-category-rows="items"]'):null;
                for(var v=0;v<visible.length;v++){ var target=visible[v].getAttribute('data-qb-item-currency')==='1'?currencyRows:itemRows; if(target)target.appendChild(visible[v]); }
                var categories=groupsEl?groupsEl.querySelectorAll('[data-qb-items-category]'):[];
                for(var cat=0;cat<categories.length;cat++){ var visibleInCategory=categories[cat].querySelectorAll('.qbItemsGroupRow:not(.qbHidden)').length; categories[cat].classList.toggle('qbHidden',visibleInCategory===0); }
                for(var d=0;d<details.length;d++){ updateInventoryNode(details[d]); updateDetailScope(details[d]); }
                var activeVisible=false; for(var a=0;a<visible.length;a++){ if((visible[a].getAttribute('data-qb-item-group')||'')===activeKey){ activeVisible=true; break; } }
                if(!activeVisible) activeKey=visible.length?(visible[0].getAttribute('data-qb-item-group')||''):'';
                setActive(activeKey);
                if(emptyEl) emptyEl.classList.toggle('qbHidden',visible.length>0);
              }
              for(var r=0;r<rows.length;r++){
                rows[r].addEventListener('click',function(){ if(!this.classList.contains('qbHidden')) setActive((this.getAttribute('data-qb-item-group')||'').toString()); });
                rows[r].addEventListener('keydown',function(event){
                  if(event.key==='Enter'||event.key===' '){ event.preventDefault(); this.click(); return; }
                  if(event.key==='ArrowDown'||event.key==='ArrowUp'||event.key==='Home'||event.key==='End'){ event.preventDefault(); moveItemFocus(this,event.key); }
                });
              }
              if(scopeEl) scopeEl.addEventListener('change',function(){
                ensureQuestSourceForCollector();
                save('scope',scopeEl.checked?'1':'0');
                applyFilters();
              });
              function sourceChanged(changed,other,key,otherKey){
                if(changed&&!changed.checked&&other&&!other.checked)other.checked=true;
                if(scopeEl&&scopeEl.checked&&questsSourceEl&&!questsSourceEl.checked){ scopeEl.checked=false; save('scope','0'); }
                save(key,changed&&changed.checked?'1':'0');
                save(otherKey,other&&other.checked?'1':'0');
                applyFilters();
              }
              if(questsSourceEl) questsSourceEl.addEventListener('change',function(){sourceChanged(questsSourceEl,hideoutSourceEl,'source-quests','source-hideout');});
              if(hideoutSourceEl) hideoutSourceEl.addEventListener('change',function(){sourceChanged(hideoutSourceEl,questsSourceEl,'source-hideout','source-quests');});
              if(firEl) firEl.addEventListener('change',function(){save('fir',firEl.checked?'1':'0');applyFilters();});
              if(sortEl) sortEl.addEventListener('change',function(){save('sort',sortEl.value);applyFilters();});
              if(neededEl) neededEl.addEventListener('change',function(){save('needed',neededEl.checked?'1':'0');applyFilters();});
              itemsWorkspace={refresh:applyFilters};
              applyFilters();
            }
            async function initItemsInventory(){
              if(!isProgress || progressTab!=='items') return true;
              if(Date.now()<nextItemsPollAt) return true;
              try{
                var url=root+'/api/items';
                if(lastItemsVersion) url+='?knownItemsVersion='+encodeURIComponent(lastItemsVersion);
                var r=await fetch(url,{cache:'no-store',headers:header});
                if(!r.ok){
                  nextItemsPollAt=0;
                  return false;
                }
                var d=await r.json();
                nextItemsPollAt=Date.now()+auxiliaryDelayMs;
                if(d&&d.unchanged){
                  lastItemsVersion=(d.itemsVersion||lastItemsVersion);
                  return true;
                }
                lastItemsVersion=(d&&d.itemsVersion)||lastItemsVersion;
                var inventory=[]; var itemCounts=(d&&d.items)||[];
                for(var i=0;i<itemCounts.length;i++){
                  var item=itemCounts[i]||{}; var id=(item.templateId||'').toString().toLowerCase();
                  if(id) inventory.push({
                    templateId:id,
                    count:Math.max(0,Number(item.count)||0),
                    foundInRaid:item.foundInRaid===true,
                    dogtagLevel:typeof item.dogtagLevel==='number'?item.dogtagLevel:null,
                    durabilityPercent:typeof item.durabilityPercent==='number'?item.durabilityPercent:null,
                    isEncoded:typeof item.isEncoded==='boolean'?item.isEncoded:null
                  });
                }
                lastItemInventoryStacks=inventory; itemInventoryLoaded=true;
                if(itemsWorkspace) itemsWorkspace.refresh();
                return true;
              }catch(e){
                nextItemsPollAt=0;
                return false;
              }
            }
            async function initSkills(){
              if(!isProgress || progressTab!=='skills') return true;
              if(Date.now()<nextSkillsPollAt) return true;
              var listEl=document.getElementById('qbSkillsGroups');
              var infoEl=document.getElementById('qbSkillsInfo');
              if(!listEl || !infoEl) return true;
              try{
                var url=root+'/api/skills';
                if(lastSkillsVersion) url+='?knownSkillsVersion='+encodeURIComponent(lastSkillsVersion);
                var r=await fetch(url,{cache:'no-store',headers:header});
                if(!r.ok){ nextSkillsPollAt=0; listEl.innerHTML='<div class="dim">Failed to load.</div>'; return false; }
                var d=await r.json();
                nextSkillsPollAt=Date.now()+auxiliaryDelayMs;
                if(d&&d.unchanged){ lastSkillsVersion=(d.skillsVersion||lastSkillsVersion); return true; }
                lastSkillsVersion=(d&&d.skillsVersion)||lastSkillsVersion;
                var groups=(d&&d.groups)||[];
                if(!groups.length){ listEl.innerHTML='<div class="dim">No skill requirements found.</div>'; infoEl.innerHTML='<section class="qbSkillsDetail active"><div class="dim">No skill requirements found.</div></section>'; return true; }
                var currentActive=listEl.querySelector('.qbSkillsCard.active');
                var selected=(currentActive&&currentActive.getAttribute('data-skill-id'))||(groups[0]&&groups[0].skillId)||'';
                function pct(cur, req){ if(!req || req<=0) return 0; var p=Math.round((cur/req)*100); if(p<0) p=0; if(p>100) p=100; return p; }
                function levelPct(g){ var start=Number(g.currentLevelStartXp)||0; var next=Number(g.nextLevelXp)||start; return g.isElite?100:pct((Number(g.currentXp)||0)-start,Math.max(1,next-start)); }
                function renderCards(){
                  var html='';
                  for(var i=0;i<groups.length;i++){
                    var g=groups[i]||{}; var active=(g.skillId===selected); var reqs=g.requirements||[]; var maxReq=0;
                    for(var j=0;j<reqs.length;j++){ var rl=(reqs[j]&&reqs[j].requiredLevel)||0; if(rl>maxReq) maxReq=rl; }
                    var lp=levelPct(g);
                    html+='<button type="button" role="option" aria-selected="'+(active?'true':'false')+'" class="qbSkillsCard'+(active?' active':'')+'" data-skill-id="'+esc(g.skillId||'')+'">';
                    html+='<span class="qbSkillsCardTop"><strong>'+esc(g.skillName||g.skillId||'Skill')+'</strong><span>Level '+(g.currentLevel||0)+'</span></span>';
                    html+='<span class="qbSkillsCardProgress"><span class="qbSkillsCardFill" style="width:'+lp+'%"></span></span>';
                    html+='<span class="qbSkillsCardMeta">'+(reqs.length||0)+' related quest'+((reqs.length||0)===1?'':'s')+(maxReq?' · highest L'+maxReq:'')+'</span></button>';
                  }
                  listEl.innerHTML=html;
                  var rows=listEl.querySelectorAll('[data-skill-id]');
                  for(var k=0;k<rows.length;k++){ rows[k].addEventListener('click', function(){ selected=(this.getAttribute('data-skill-id')||'').toString(); renderCards(); renderInfo(); }); }
                }
                function renderInfo(){
                  var g=null; for(var i=0;i<groups.length;i++){ if((groups[i]||{}).skillId===selected){ g=groups[i]; break; } }
                  if(!g){ infoEl.innerHTML='<section class="qbSkillsDetail active"><div class="dim">Select a skill.</div></section>'; return; }
                  var reqs=g.requirements||[]; var curXp=(g.currentXp||0); var curLvl=(g.currentLevel||0); var nextXp=(g.nextLevelXp||g.currentLevelStartXp||0); var currentPct=levelPct(g);
                  var html='';
                  html+='<section class="qbSkillsDetail active">';
                  html+='<div class="qbSkillsDetailTitle"><div><div class="name">'+esc(g.skillName||g.skillId||'Skill')+'</div><div class="sub">Progress toward the next skill level and quests that depend on it</div></div></div>';
                  html+='<div class="qbSkillsSummaryGrid"><div><span>Current level</span><strong>'+curLvl+'</strong></div><div><span>Total XP</span><strong>'+curXp+'</strong></div><div><span>Next level</span><strong>'+(g.isElite?'Elite':nextXp+' XP')+'</strong></div><div><span>Related quests</span><strong>'+reqs.length+'</strong></div></div>';
                  html+='<div class="qbSkillsDetailProgress"><div class="qbItemProgressBar qbItemProgressBarGroup" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-valuenow="'+currentPct+'"><div class="qbItemProgressFill" style="width:'+currentPct+'%"></div></div><div class="qbHideoutProgressPercent">'+currentPct+'%</div></div>';
                  html+='<table class="qbItemSubTable qbSkillsReqTable"><thead><tr><th>Quest</th><th>Trader</th><th>Required</th><th>Current progress</th></tr></thead><tbody>';
                  for(var j=0;j<reqs.length;j++){
                    var rq=reqs[j]||{}; var reqLvl=(rq.requiredLevel||0); var reqXp=(rq.requiredTotalXp||0); var rp=pct(curXp, reqXp);
                    var status=lastQuestStatusById[(rq.questId||'').toString()]; if(typeof status!=='number')status=0;
                    html+='<tr><td><div class="qbSkillsQuestName"><span>'+esc(rq.questTitle||'Quest')+'</span><span class="qbQuestStatusBadge '+questStatusClass(status)+'">'+esc(questStatusText(status))+'</span></div></td><td>'+esc(rq.traderName||'')+'</td><td>Level '+reqLvl+'</td><td><div class="qbItemProgressRow"><div class="qbItemProgressBar qbItemProgressBarObjective" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-valuenow="'+rp+'"><div class="qbItemProgressFill" style="width:'+rp+'%"></div></div><span class="qbItemProgressPercent">'+rp+'%</span><span class="qbItemProgressCount">'+curXp+'/'+reqXp+'</span></div></td></tr>';
                  }
                  html+='</tbody></table></section>';
                  infoEl.innerHTML=html;
                }
                renderCards(); renderInfo();
                return true;
              }catch(e){ nextSkillsPollAt=0; listEl.innerHTML='<div class="dim">Failed to load.</div>'; return false; }
            }
            async function initHideout(){
              if(!isProgress || progressTab!=='hideout') return true;
              if(Date.now()<nextHideoutPollAt) return true;
              var listEl=document.getElementById('qbHideoutAreas');
              var infoEl=document.getElementById('qbHideoutInfo');
              if(!listEl || !infoEl) return true;
              try{
                var url=root+'/api/hideout';
                if(lastHideoutVersion) url+='?knownHideoutVersion='+encodeURIComponent(lastHideoutVersion);
                var r=await fetch(url,{cache:'no-store',headers:header});
                if(!r.ok){ nextHideoutPollAt=0; listEl.innerHTML='<div class="dim">Failed to load.</div>'; return false; }
                var d=await r.json();
                nextHideoutPollAt=Date.now()+auxiliaryDelayMs;
                if(d&&d.unchanged){ lastHideoutVersion=(d.hideoutVersion||lastHideoutVersion); return true; }
                lastHideoutVersion=(d&&d.hideoutVersion)||lastHideoutVersion;
                var areas=(d&&d.areas)||[];
                if(!areas.length){ listEl.innerHTML='<div class="dim">No hideout data.</div>'; return true; }
                var currentActive=listEl.querySelector('.qbHideoutAreaCard.active');
                var selected=(currentActive?parseInt(currentActive.getAttribute('data-area-type')||'0',10):0)||(areas[0]&&areas[0].type)||0;
                function pct01(x){ if(typeof x!=='number') return 0; if(x<0) return 0; if(x>1) return 1; return x; }
                function renderCards(){
                  var html='';
                  for(var i=0;i<areas.length;i++){
                    var a=areas[i]||{}; var t=(a.type||0); var active=(t===selected); var lvl=(a.currentLevel||0); var max=(a.maxLevel||0); var p=Math.round(pct01(a.progress01)*100); var constructing=!!a.isConstructing;
                    html+='<button type="button" role="option" aria-selected="'+(active?'true':'false')+'" class="qbHideoutAreaCard'+(active?' active':'')+(constructing?' is-constructing':'')+'" data-area-type="'+t+'"><span class="qbHideoutAreaTop"><strong>'+esc(a.name||('Area '+t))+'</strong><span>Level '+lvl+'/'+max+'</span></span><span class="qbHideoutBar"><span class="qbHideoutFill" style="width:'+p+'%"></span></span><span class="qbHideoutAreaFoot">'+(constructing?'Constructing':p+'% complete')+'</span></button>';
                  }
                  listEl.innerHTML=html;
                  var rows=listEl.querySelectorAll('[data-area-type]');
                  for(var j=0;j<rows.length;j++){ rows[j].addEventListener('click', function(){ selected=parseInt(this.getAttribute('data-area-type')||'0',10)||0; renderCards(); renderInfo(); }); }
                }
                function renderInfo(){
                  var a=null; for(var i=0;i<areas.length;i++){ if((areas[i]||{}).type===selected){ a=areas[i]; break; } }
                  if(!a){ infoEl.innerHTML='<div class="dim">Select an area.</div>'; return; }
                  var lvl=(a.currentLevel||0); var max=(a.maxLevel||0); var p=Math.round(pct01(a.progress01)*100); var stages=(a.upcomingStages&&a.upcomingStages.length)?a.upcomingStages:(a.nextStage?[a.nextStage]:[]); var html='';
                  html+='<section class="qbHideoutDetail active"><div class="qbHideoutInfoTitle"><div><div class="name">'+esc(a.name||'')+'</div><div class="sub">Current station progress and upcoming upgrade requirements</div></div><span class="qbHideoutChip">Level '+lvl+' / '+max+'</span>'+(a.isConstructing?'<span class="qbHideoutChip is-constructing">Currently constructing</span>':'')+'</div>';
                  html+='<div class="qbHideoutDetailProgress"><div class="qbHideoutBar"><div class="qbHideoutFill" style="width:'+p+'%"></div></div><div class="qbHideoutProgressPercent">'+p+'%</div></div>';
                  if(a.currentStageDescription) html+='<div class="sub">'+esc(a.currentStageDescription)+'</div>';
                  if(stages.length){
                    html+='<div class="qbHideoutTableWrap"><table class="qbItemSubTable qbHideoutRequirementTable"><thead><tr><th>Upgrade</th><th>Type</th><th>Requirement</th><th>Progress</th></tr></thead><tbody>';
                    for(var si=0;si<stages.length;si++){
                      var st=stages[si]||{}; var reqs=st.requirements||[];
                      if(!reqs.length){ html+='<tr><td>Level '+(st.level||0)+'</td><td colspan="3" class="dim">No requirements</td></tr>'; continue; }
                      for(var rj=0;rj<reqs.length;rj++){
                        var rq=reqs[rj]||{}; var cur=(typeof rq.current==='number')?rq.current:null; var req=(typeof rq.required==='number')?rq.required:null; var fir=!!rq.requiresFoundInRaid;
                        var kind=(rq.kind||'Requirement').toString(); var kindLabel=kind==='TraderLoyalty'?'Trader loyalty':kind==='Area'?'Hideout area':kind;
                        html+='<tr class="'+(rq.isMet?'is-met':'')+'">';
                        if(rj===0)html+='<td rowspan="'+reqs.length+'"><strong>Level '+(st.level||0)+'</strong>'+(st.description?'<div class="dim">'+esc(st.description)+'</div>':'')+'</td>';
                        html+='<td>'+esc(kindLabel)+'</td><td>'+esc(rq.display||'')+(fir?'<span class="qbHideoutFirCheck" title="Found in raid">✓</span>':'')+'</td><td><span class="qbHideoutRequirementState '+(rq.isMet?'is-ready':'')+'">'+(rq.isMet?'Ready':(cur!==null&&req!==null?cur+'/'+req:'Missing'))+'</span></td></tr>';
                      }
                    }
                    html+='</tbody></table></div>';
                  } else { html+='<div class="dim">Max level reached.</div>'; }
                  html+='</section>'; infoEl.innerHTML=html;
                }
                renderCards(); renderInfo();
                return true;
              }catch(e){ nextHideoutPollAt=0; listEl.innerHTML='<div class="dim">Failed to load.</div>'; return false; }
            }
            async function tick(){
              try{
                if(document.visibilityState==='hidden'){ schedule(30000); return; }
                var itemsOk=await initItemsInventory();
                var skillsOk=await initSkills();
                var hideoutOk=await initHideout();
                var url=root+'/api/status';
                if(lastStatusVersion) url+='?knownStatusVersion='+encodeURIComponent(lastStatusVersion);
                var r=await fetch(url,{cache:'no-store',headers:header});
                if(!r.ok){ showInitialLoadError('The server returned HTTP '+r.status+'. Retrying automatically.'); schedule(retryDelay()); return; }
                var d=await r.json();
                var profile=(d&&d.profile)||null;
                setProfileLabel(profile);
                var iv=(d&&d.indexVersion)||'';
                if(iv){ if(!lastIndexVersion) lastIndexVersion=iv; else if(iv!==lastIndexVersion){ window.location.reload(); return; } }
                var sv=(d&&d.statusVersion)||'';
                if(d&&d.unchanged){
                  if(!initialTableReady){ lastStatusVersion=''; showInitialLoadError('The server returned no initial quest status. Retrying automatically.'); schedule(retryDelay()); return; }
                  lastStatusVersion=(sv||lastStatusVersion);
                  schedule(itemsOk&&skillsOk&&hideoutOk?healthyDelay():retryDelay()); return;
                }
                applyTraderInfo((d&&d.traders)||[]);
                var qs=(d&&d.quests)||[]; var qst={}; var obj={}; var objp={};
                for(var i=0;i<qs.length;i++){
                  var q=qs[i]||{}; if(q.questId) qst[q.questId]=q.status; var os=q.objectives||[];
                  for(var j=0;j<os.length;j++){ var o=os[j]||{}; if(o.objectiveId){ obj[o.objectiveId]=o.state; if(o.progress && typeof o.progress.current!=='undefined' && typeof o.progress.required!=='undefined' && typeof o.progress.percent!=='undefined'){ objp[o.objectiveId]=o.progress.current+'/'+o.progress.required+'/'+o.progress.percent; } } }
                }
                lastQuestStatusById=qst; lastObjectiveStateById=obj; lastObjectiveProgressById=objp;
                var stateEls=getDom().objectiveStateEls;
                for(var s=0;s<stateEls.length;s++){ var el=stateEls[s]; var oid=el.getAttribute('data-objective-id'); var st=obj[oid]; if(typeof st!=='number') st=2; el.textContent=glyph(st); el.classList.remove('is-complete','is-inprogress','is-unknown'); el.classList.add(objClass(st)); }
                applyBtrDriverQuestFamilies();
                applyQuestStatusBadges();
                applyQuestVisibility(); applyProgressQuestStats(); applyProgressUnlockStats(); applyProgressItemStats(); applyGunsmithStats();
                lastStatusVersion=sv||lastStatusVersion;
                revealInitialTableView();
                schedule(itemsOk&&skillsOk&&hideoutOk?healthyDelay():retryDelay());
              }catch(e){ showInitialLoadError('The quest status response could not be loaded. Retrying automatically.'); schedule(retryDelay()); }
            }
            bindPersist('qbHideCompleted', function(){ applyBtrDriverQuestFamilies(); applyQuestVisibility(); });
            bindPersist('qbHideLocked', function(){ applyBtrDriverQuestFamilies(); applyQuestVisibility(); });
            initQuestPaneLayout();
            initItemsLayout();
            getDom();
            initInitialLoadSurface();
            document.addEventListener('visibilitychange', function(){ if(document.visibilityState==='visible') schedule(0); });
            schedule(0);
            }());
""";
}
