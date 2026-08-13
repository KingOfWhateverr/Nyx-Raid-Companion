namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

internal static class QuestBoardGraphScript
{
    internal const string Value = """
(function(){
  function pkey(id){ return 'qb:cb:'+id; }
  function restoreCb(id){
    var el=document.getElementById(id);
    if(!el) return null;
    var value=null;
    try{ value=sessionStorage.getItem(pkey(id)); }catch(e){}
    if(value==='1') el.checked=true;
    else if(value==='0') el.checked=false;
    return el;
  }
  function bindPersist(id,fn){
    var el=restoreCb(id);
    if(!el) return;
    el.addEventListener('change',function(){
      try{ sessionStorage.setItem(pkey(id),el.checked?'1':'0'); }catch(e){}
      if(fn) fn();
    });
  }
  function readFlag(key){
    try{ return sessionStorage.getItem(pkey(key))==='1'; }catch(e){ return false; }
  }
  function writeFlag(key,value){
    try{ sessionStorage.setItem(pkey(key),value?'1':'0'); }catch(e){}
  }
  function readValue(key){
    try{ return (sessionStorage.getItem('qb:graph:'+key)||'').toString(); }catch(e){ return ''; }
  }
  function writeValue(key,value){
    try{ sessionStorage.setItem('qb:graph:'+key,(value||'').toString()); }catch(e){}
  }
  function clamp(value,min,max){ return Math.max(min,Math.min(max,value)); }
  function prefersReducedMotion(){
    return !!(window.matchMedia&&window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  }
  function graphScrollBehavior(){ return prefersReducedMotion()?'auto':'smooth'; }

  function applyEdgeToggles(){
    var collector=document.getElementById('qbToggleCollectorEdges');
    var networkProvider=document.getElementById('qbToggleNetworkProviderEdges');
    var crossTrader=document.getElementById('qbToggleCrossTraderEdges');
    var showCollector=collector?!!collector.checked:false;
    var showNetworkProvider=networkProvider?!!networkProvider.checked:true;
    var hideCrossTrader=crossTrader?!!crossTrader.checked:false;
    var edges=document.querySelectorAll('.graphsvg .graphedge');
    for(var i=0;i<edges.length;i++){
      var edge=edges[i];
      var hide=false;
      if(hideCrossTrader&&edge.classList.contains('edge-cross')) hide=true;
      if(!showCollector&&edge.classList.contains('edge-collector')&&!edge.classList.contains('edge-collector-owner')) hide=true;
      if(!showNetworkProvider&&edge.classList.contains('edge-netprov')&&!edge.classList.contains('edge-netprov-owner')) hide=true;
      edge.style.display=hide?'none':'';
    }
  }

  function updateInspectorButton(button,collapsed){
    if(!button) return;
    button.textContent=collapsed?'Show details':'Hide details';
    button.setAttribute('aria-expanded',collapsed?'false':'true');
  }
  function applyInspectorCollapsed(){
    var panes=document.querySelectorAll('.qbGraphPane');
    for(var i=0;i<panes.length;i++){
      var pane=panes[i];
      var collapsed=readFlag('qbGraphInspectorCollapsed');
      pane.classList.toggle('qbGraphPaneCollapsed',collapsed);
      var button=pane.parentNode?pane.parentNode.querySelector('[data-qb-graph-inspector-toggle]'):null;
      updateInspectorButton(button,collapsed);
    }
  }
  function bindInspectorToggle(){
    var buttons=document.querySelectorAll('[data-qb-graph-inspector-toggle]');
    for(var i=0;i<buttons.length;i++){
      buttons[i].addEventListener('click',function(){
        var collapsed=!readFlag('qbGraphInspectorCollapsed');
        writeFlag('qbGraphInspectorCollapsed',collapsed);
        applyInspectorCollapsed();
      });
    }
    applyInspectorCollapsed();
  }

  function graphNodes(scroller){
    return scroller?Array.prototype.slice.call(scroller.querySelectorAll('.graphnodewrap[data-qb-pane-key]')):[];
  }
  function nodeKey(node){
    return node?(node.getAttribute('data-qb-pane-key')||node.getAttribute('data-quest-id')||'').toString():'';
  }
  function nodeTitle(node){
    return node?(node.getAttribute('data-qb-quest-title')||'Quest').toString():'None';
  }
  function isNodeVisible(node){
    return !!node&&!node.classList.contains('qbHidden')&&!node.classList.contains('qbFamilyHidden');
  }
  function nodeStatusText(node){
    var label=node?node.querySelector('.graphStatusBadgeText'):null;
    return label?(label.textContent||'').toString():'';
  }
  function laneAnchorNode(scroller,traderKey){
    var nodes=graphNodes(scroller).filter(function(node){
      return isNodeVisible(node)&&(node.getAttribute('data-qb-trader-key')||'')===traderKey;
    });
    for(var i=0;i<nodes.length;i++){
      if(nodes[i].classList.contains('active')) return nodes[i];
    }
    for(var j=0;j<nodes.length;j++){
      if(nodes[j].querySelector('.graphStatusBadge.is-status-active')) return nodes[j];
    }
    for(var k=0;k<nodes.length;k++){
      if(nodeStatusText(nodes[k])==='Available') return nodes[k];
    }
    return nodes.length?nodes[0]:null;
  }
  function nodeBounds(node){
    if(!node||typeof node.getBBox!=='function') return null;
    try{ return node.getBBox(); }catch(e){ return null; }
  }
  function scrollToNode(scroller,node,behavior,includeHorizontal){
    var bounds=nodeBounds(node);
    if(!scroller||!bounds) return;
    var maxLeft=Math.max(0,scroller.scrollWidth-scroller.clientWidth);
    var maxTop=Math.max(0,scroller.scrollHeight-scroller.clientHeight);
    var options={
      left:includeHorizontal===false?scroller.scrollLeft:clamp(bounds.x+(bounds.width/2)-(scroller.clientWidth/2),0,maxLeft),
      top:clamp(bounds.y+(bounds.height/2)-(scroller.clientHeight/2),0,maxTop),
      behavior:behavior||'auto'
    };
    scroller.scrollTo(options);
  }
  function updateSelectionContext(explorer,node){
    if(!explorer) return;
    var label=explorer.querySelector('[data-qb-graph-selection-label]');
    var title=nodeTitle(node);
    if(label&&label.textContent!==title) label.textContent=title;
  }
  function activeGraphNode(pane){
    if(!pane) return null;
    var active=pane.querySelector('.graphnodewrap.active');
    return isNodeVisible(active)?active:null;
  }
  function dispatchGraphNodeActivation(node){
    if(!node) return;
    node.dispatchEvent(new MouseEvent('click',{bubbles:true,cancelable:true,view:window}));
  }

  function applyLaneFocus(scroller,traderKey){
    if(!scroller) return;
    var elements=scroller.querySelectorAll('[data-qb-trader-key]');
    for(var i=0;i<elements.length;i++){
      var focused=(elements[i].getAttribute('data-qb-trader-key')||'')===traderKey;
      elements[i].classList.toggle('is-lane-focused',focused);
      elements[i].classList.toggle('is-lane-muted',!focused);
    }
    var explorer=scroller.closest('.qbGraphExplorer');
    var focusLabel=explorer?explorer.querySelector('[data-qb-graph-focus-label]'):null;
    var navButtons=explorer?explorer.querySelectorAll('[data-qb-trader-nav-target]'):[];
    var navButton=null;
    for(var j=0;j<navButtons.length;j++){
      if((navButtons[j].getAttribute('data-qb-trader-nav-target')||'')===traderKey){ navButton=navButtons[j]; break; }
    }
    var traderLabel=navButton?(navButton.getAttribute('data-qb-trader-label')||'Trader').toString():'';
    if(focusLabel&&traderLabel&&focusLabel.textContent!==traderLabel) focusLabel.textContent=traderLabel;
  }
  function keepTraderButtonVisible(button){
    var list=button?button.parentNode:null;
    if(!list) return;
    var left=button.offsetLeft;
    var right=left+button.offsetWidth;
    if(left<list.scrollLeft) list.scrollLeft=left;
    else if(right>list.scrollLeft+list.clientWidth) list.scrollLeft=right-list.clientWidth;
  }
  function updateTraderContext(nav,button,index,count){
    var context=nav.querySelector('[data-qb-trader-context]');
    var name=context?context.querySelector('[data-qb-trader-context-name]'):null;
    var position=context?context.querySelector('[data-qb-trader-context-position]'):null;
    var traderName=(button.getAttribute('data-qb-trader-label')||button.textContent||'Trader').toString();
    var traderPosition=(index+1)+' of '+count;
    if(name&&name.textContent!==traderName) name.textContent=traderName;
    if(position&&position.textContent!==traderPosition) position.textContent=traderPosition;
  }
  function syncTraderNav(nav,scroller,buttons,previousButton,nextButton){
    if(!nav||!scroller||!buttons.length) return;
    var viewportCenter=scroller.scrollLeft+(scroller.clientWidth/2);
    var activeIndex=0;
    var bestDistance=Infinity;
    for(var i=0;i<buttons.length;i++){
      var center=parseFloat(buttons[i].getAttribute('data-qb-trader-center')||'0');
      var distance=Math.abs(center-viewportCenter);
      if(distance<bestDistance){ bestDistance=distance; activeIndex=i; }
    }
    var activeTraderKey=(buttons[activeIndex].getAttribute('data-qb-trader-nav-target')||'').toString();
    var lastTraderKey=(nav.getAttribute('data-qb-active-trader-key')||'').toString();
    var lastTraderIndex=parseInt(nav.getAttribute('data-qb-active-trader-index')||'-1',10);
    if(lastTraderKey===activeTraderKey&&lastTraderIndex===activeIndex) return;
    for(var j=0;j<buttons.length;j++){
      var active=j===activeIndex;
      buttons[j].classList.toggle('is-active',active);
      buttons[j].setAttribute('aria-selected',active?'true':'false');
      buttons[j].setAttribute('tabindex',active?'0':'-1');
    }
    if(previousButton) previousButton.disabled=activeIndex<=0;
    if(nextButton) nextButton.disabled=activeIndex>=buttons.length-1;
    nav.setAttribute('data-qb-active-trader-index',String(activeIndex));
    nav.setAttribute('data-qb-active-trader-key',activeTraderKey);
    updateTraderContext(nav,buttons[activeIndex],activeIndex,buttons.length);
    keepTraderButtonVisible(buttons[activeIndex]);
    applyLaneFocus(scroller,activeTraderKey);
  }
  function scrollToTrader(scroller,button,behavior,alignDepth){
    if(!scroller||!button) return;
    var center=parseFloat(button.getAttribute('data-qb-trader-center')||'0');
    var maxLeft=Math.max(0,scroller.scrollWidth-scroller.clientWidth);
    var top=scroller.scrollTop;
    if(alignDepth){
      var traderKey=(button.getAttribute('data-qb-trader-nav-target')||'').toString();
      var anchor=laneAnchorNode(scroller,traderKey);
      var bounds=nodeBounds(anchor);
      if(bounds){ top=clamp(bounds.y+(bounds.height/2)-(scroller.clientHeight/2),0,Math.max(0,scroller.scrollHeight-scroller.clientHeight)); }
    }
    scroller.scrollTo({
      left:clamp(center-(scroller.clientWidth/2),0,maxLeft),
      top:top,
      behavior:behavior||'auto'
    });
  }

  function bindTraderNavigation(){
    var navs=document.querySelectorAll('[data-qb-trader-nav]');
    for(var i=0;i<navs.length;i++){
      (function(nav){
        var explorer=nav.closest('.qbGraphExplorer');
        var pane=explorer?explorer.querySelector('.qbGraphPane'):null;
        var scroller=pane?pane.querySelector('.graphwrap'):null;
        var buttons=Array.prototype.slice.call(nav.querySelectorAll('[data-qb-trader-nav-target]'));
        if(!scroller||!buttons.length) return;
        var previousButton=nav.querySelector('[data-qb-trader-nav-prev]');
        var nextButton=nav.querySelector('[data-qb-trader-nav-next]');
        var rafToken=0;
        function requestSync(){
          if(rafToken) return;
          rafToken=window.requestAnimationFrame(function(){
            rafToken=0;
            syncTraderNav(nav,scroller,buttons,previousButton,nextButton);
          });
        }
        function focusTrader(index){
          var clampedIndex=Math.max(0,Math.min(buttons.length-1,index));
          var button=buttons[clampedIndex];
          if(!button) return;
          button.focus();
          scrollToTrader(scroller,button,graphScrollBehavior(),true);
        }
        for(var j=0;j<buttons.length;j++){
          buttons[j].addEventListener('click',function(){ scrollToTrader(scroller,this,graphScrollBehavior(),true); });
          buttons[j].addEventListener('keydown',function(event){
            var currentIndex=buttons.indexOf(this);
            if(currentIndex<0) return;
            var targetIndex=currentIndex;
            switch(event.key){
              case 'ArrowLeft': targetIndex=currentIndex-1; break;
              case 'ArrowRight': targetIndex=currentIndex+1; break;
              case 'Home': targetIndex=0; break;
              case 'End': targetIndex=buttons.length-1; break;
              default: return;
            }
            event.preventDefault();
            focusTrader(targetIndex);
          });
        }
        if(previousButton){
          previousButton.addEventListener('click',function(){
            var activeIndex=parseInt(nav.getAttribute('data-qb-active-trader-index')||'0',10);
            focusTrader(activeIndex-1);
          });
        }
        if(nextButton){
          nextButton.addEventListener('click',function(){
            var activeIndex=parseInt(nav.getAttribute('data-qb-active-trader-index')||'0',10);
            focusTrader(activeIndex+1);
          });
        }
        scroller.addEventListener('scroll',requestSync,{passive:true});
        window.addEventListener('resize',requestSync);
        requestSync();
      })(navs[i]);
    }
  }

  function bindQuestFocus(){
    var explorers=document.querySelectorAll('.qbGraphExplorer');
    for(var i=0;i<explorers.length;i++){
      (function(explorer){
        var pane=explorer.querySelector('.qbGraphPane');
        var scroller=pane?pane.querySelector('.graphwrap'):null;
        var nodes=graphNodes(scroller);
        if(!pane||!scroller||!nodes.length) return;
        var centerButton=explorer.querySelector('[data-qb-graph-center-selection]');
        var initialFocusDone=false;
        var focusQueued=false;

        function rememberAndCenter(node,behavior){
          if(!node) return;
          writeValue('selectedQuest',nodeKey(node));
          updateSelectionContext(explorer,node);
          window.requestAnimationFrame(function(){
            var active=activeGraphNode(pane)||node;
            updateSelectionContext(explorer,active);
            scrollToNode(scroller,active,behavior,true);
          });
        }
        function chooseInitialNode(){
          var requested='';
          try{ requested=(new URLSearchParams(window.location.search).get('quest')||'').toString(); }catch(e){}
          if(requested){
            for(var q=0;q<nodes.length;q++){
              if((nodes[q].getAttribute('data-quest-id')||'').toString().toLowerCase()===requested.toLowerCase()&&isNodeVisible(nodes[q])) return nodes[q];
            }
          }
          var remembered=readValue('selectedQuest');
          if(remembered){
            for(var r=0;r<nodes.length;r++){
              if(nodeKey(nodes[r])===remembered&&isNodeVisible(nodes[r])) return nodes[r];
            }
          }
          for(var a=0;a<nodes.length;a++){
            if(isNodeVisible(nodes[a])&&nodes[a].querySelector('.graphStatusBadge.is-status-active')) return nodes[a];
          }
          for(var v=0;v<nodes.length;v++){
            if(isNodeVisible(nodes[v])&&nodeStatusText(nodes[v])==='Available') return nodes[v];
          }
          return activeGraphNode(pane)||nodes.filter(isNodeVisible)[0]||nodes[0];
        }
        function runInitialFocus(){
          focusQueued=false;
          if(initialFocusDone) return;
          var node=chooseInitialNode();
          if(!node) return;
          initialFocusDone=true;
          if(!node.classList.contains('active')) dispatchGraphNodeActivation(node);
          rememberAndCenter(node,'auto');
        }
        function queueInitialFocus(){
          if(initialFocusDone||focusQueued) return;
          focusQueued=true;
          window.requestAnimationFrame(runInitialFocus);
        }
        for(var n=0;n<nodes.length;n++){
          nodes[n].addEventListener('click',function(){ rememberAndCenter(this,graphScrollBehavior()); });
          nodes[n].addEventListener('keydown',function(event){
            if(event.key==='Enter'||event.key===' '||event.key==='Spacebar') rememberAndCenter(this,graphScrollBehavior());
          });
        }
        if(centerButton){
          centerButton.addEventListener('click',function(){
            var node=activeGraphNode(pane)||chooseInitialNode();
            if(node) rememberAndCenter(node,graphScrollBehavior());
          });
        }
        var observer=new MutationObserver(function(mutations){
          var statusChanged=false;
          var selectionChanged=false;
          for(var m=0;m<mutations.length;m++){
            var target=mutations[m].target;
            if(target&&target.classList&&target.classList.contains('graphStatusBadge')) statusChanged=true;
            if(target&&target.classList&&target.classList.contains('graphnodewrap')) selectionChanged=true;
          }
          if(statusChanged) queueInitialFocus();
          if(selectionChanged){
            var active=activeGraphNode(pane);
            if(active) updateSelectionContext(explorer,active);
          }
        });
        observer.observe(pane,{subtree:true,attributes:true,attributeFilter:['class']});
      })(explorers[i]);
    }
  }

  bindPersist('qbToggleCollectorEdges',applyEdgeToggles);
  bindPersist('qbToggleNetworkProviderEdges',applyEdgeToggles);
  bindPersist('qbToggleCrossTraderEdges',applyEdgeToggles);
  applyEdgeToggles();
  bindInspectorToggle();
  bindTraderNavigation();
  bindQuestFocus();
}());
""";
}
