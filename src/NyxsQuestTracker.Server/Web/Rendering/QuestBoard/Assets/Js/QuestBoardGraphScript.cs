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

  function bindQuestDialog(explorer){
    var dialog=explorer?explorer.querySelector('[data-qb-graph-dialog]'):null;
    if(!dialog||typeof dialog.showModal!=='function') return null;
    var closeButton=dialog.querySelector('[data-qb-graph-dialog-close]');
    var title=dialog.querySelector('#qbGraphDialogTitle');
    var lastTrigger=null;
    function closeDialog(){ if(dialog.open) dialog.close(); }
    function openDialog(node){
      if(!node) return;
      lastTrigger=node;
      if(title) title.textContent='Quest details: '+nodeTitle(node);
      if(!dialog.open) dialog.showModal();
      window.requestAnimationFrame(function(){ if(closeButton) closeButton.focus(); });
    }
    if(closeButton) closeButton.addEventListener('click',closeDialog);
    dialog.addEventListener('click',function(event){
      if(event.target!==dialog) return;
      var rect=dialog.getBoundingClientRect();
      if(event.clientX<rect.left||event.clientX>rect.right||event.clientY<rect.top||event.clientY>rect.bottom) closeDialog();
    });
    dialog.addEventListener('close',function(){
      if(lastTrigger&&document.contains(lastTrigger)) lastTrigger.focus({preventScroll:true});
    });
    return {open:openDialog,close:closeDialog,element:dialog};
  }

  function bindQuestFocus(){
    var explorers=document.querySelectorAll('.qbGraphExplorer');
    for(var i=0;i<explorers.length;i++){
      (function(explorer){
        var pane=explorer.querySelector('.qbGraphPane');
        var scroller=pane?pane.querySelector('.graphwrap'):null;
        var nodes=graphNodes(scroller);
        if(!pane||!scroller||!nodes.length) return;
        var questDialog=bindQuestDialog(explorer);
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
          nodes[n].addEventListener('click',function(event){
            rememberAndCenter(this,graphScrollBehavior());
            if(event&&event.isTrusted&&questDialog) questDialog.open(this);
          });
          nodes[n].addEventListener('keydown',function(event){
            if(event.key==='Enter'||event.key===' '||event.key==='Spacebar'){
              rememberAndCenter(this,graphScrollBehavior());
              if(event.isTrusted&&questDialog) questDialog.open(this);
            }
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
  bindQuestFocus();
}());
""";
}
