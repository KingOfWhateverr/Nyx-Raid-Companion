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
    var scale=Number(scroller._qbGraphScale)||1;
    var maxLeft=Math.max(0,scroller.scrollWidth-scroller.clientWidth);
    var maxTop=Math.max(0,scroller.scrollHeight-scroller.clientHeight);
    var options={
      left:includeHorizontal===false?scroller.scrollLeft:clamp((bounds.x+(bounds.width/2))*scale-(scroller.clientWidth/2),0,maxLeft),
      top:clamp((bounds.y+(bounds.height/2))*scale-(scroller.clientHeight/2),0,maxTop),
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
  function setRovingNode(nodes,active){
    for(var i=0;i<nodes.length;i++) nodes[i].tabIndex=nodes[i]===active?0:-1;
  }
  function directionalNode(nodes,origin,key){
    var from=nodeBounds(origin);
    if(!from) return null;
    var fromX=from.x+(from.width/2);
    var fromY=from.y+(from.height/2);
    var best=null;
    var bestScore=Number.POSITIVE_INFINITY;
    for(var i=0;i<nodes.length;i++){
      var candidate=nodes[i];
      if(candidate===origin||!isNodeVisible(candidate)) continue;
      var bounds=nodeBounds(candidate);
      if(!bounds) continue;
      var dx=(bounds.x+(bounds.width/2))-fromX;
      var dy=(bounds.y+(bounds.height/2))-fromY;
      var primary=0;
      var secondary=0;
      if(key==='ArrowLeft'&&dx<0){ primary=-dx; secondary=Math.abs(dy); }
      else if(key==='ArrowRight'&&dx>0){ primary=dx; secondary=Math.abs(dy); }
      else if(key==='ArrowUp'&&dy<0){ primary=-dy; secondary=Math.abs(dx); }
      else if(key==='ArrowDown'&&dy>0){ primary=dy; secondary=Math.abs(dx); }
      else continue;
      var score=primary+(secondary*1.8);
      if(score<bestScore){ bestScore=score; best=candidate; }
    }
    return best;
  }

  function bindShortcutDialog(explorer){
    var dialog=explorer?explorer.querySelector('[data-qb-graph-shortcuts-dialog]'):null;
    var openButton=explorer?explorer.querySelector('[data-qb-graph-shortcuts-open]'):null;
    if(!dialog||typeof dialog.showModal!=='function') return null;
    var closeButton=dialog.querySelector('[data-qb-graph-shortcuts-close]');
    var lastTrigger=null;
    function close(){ if(dialog.open) dialog.close(); }
    function open(trigger){
      lastTrigger=trigger||document.activeElement;
      if(!dialog.open) dialog.showModal();
      window.requestAnimationFrame(function(){ if(closeButton) closeButton.focus(); });
    }
    if(openButton) openButton.addEventListener('click',function(){ open(openButton); });
    if(closeButton) closeButton.addEventListener('click',close);
    dialog.addEventListener('click',function(event){
      if(event.target!==dialog) return;
      var rect=dialog.getBoundingClientRect();
      if(event.clientX<rect.left||event.clientX>rect.right||event.clientY<rect.top||event.clientY>rect.bottom) close();
    });
    dialog.addEventListener('close',function(){
      if(lastTrigger&&document.contains(lastTrigger)&&typeof lastTrigger.focus==='function') lastTrigger.focus({preventScroll:true});
    });
    return {open:open,element:dialog};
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

  function bindGraphViewport(explorer,pane,scroller,nodes,activateNode){
    var svg=scroller?scroller.querySelector('.graphsvg'):null;
    if(!svg) return null;
    var baseWidth=parseFloat(svg.getAttribute('width')||'0');
    var baseHeight=parseFloat(svg.getAttribute('height')||'0');
    if(!(baseWidth>0)||!(baseHeight>0)) return null;
    var maxScale=2;
    var scale=1;
    var zoomLabel=explorer.querySelector('[data-qb-graph-zoom-level]');
    var zoomIn=explorer.querySelector('[data-qb-graph-zoom-in]');
    var zoomOut=explorer.querySelector('[data-qb-graph-zoom-out]');
    var fitButton=explorer.querySelector('[data-qb-graph-fit]');
    var resetButton=explorer.querySelector('[data-qb-graph-reset]');
    var shortcuts=bindShortcutDialog(explorer);

    function minimumScale(){
      if(!scroller.clientWidth||!scroller.clientHeight) return 0.05;
      return clamp(Math.min(1,scroller.clientWidth/baseWidth,scroller.clientHeight/baseHeight),0.05,1);
    }
    function updateZoomUi(){
      if(zoomLabel) zoomLabel.textContent=Math.round(scale*100)+'%';
      if(zoomIn) zoomIn.disabled=scale>=maxScale-0.001;
      if(zoomOut) zoomOut.disabled=scale<=minimumScale()+0.001;
    }
    function applyScale(next,anchorX,anchorY,persist){
      var oldScale=scale;
      next=clamp(next,minimumScale(),maxScale);
      var x=typeof anchorX==='number'?anchorX:scroller.clientWidth/2;
      var y=typeof anchorY==='number'?anchorY:scroller.clientHeight/2;
      var contentX=(scroller.scrollLeft+x)/oldScale;
      var contentY=(scroller.scrollTop+y)/oldScale;
      scale=next;
      scroller._qbGraphScale=scale;
      svg.style.width=Math.round(baseWidth*scale)+'px';
      svg.style.height=Math.round(baseHeight*scale)+'px';
      updateZoomUi();
      if(persist!==false) writeValue('zoom',scale.toFixed(4));
      window.requestAnimationFrame(function(){
        var maxLeft=Math.max(0,scroller.scrollWidth-scroller.clientWidth);
        var maxTop=Math.max(0,scroller.scrollHeight-scroller.clientHeight);
        scroller.scrollTo({left:clamp((contentX*scale)-x,0,maxLeft),top:clamp((contentY*scale)-y,0,maxTop),behavior:'auto'});
      });
    }
    function zoomBy(factor,anchorX,anchorY){ applyScale(scale*factor,anchorX,anchorY,true); }
    function fit(){
      applyScale(minimumScale(),0,0,true);
      window.requestAnimationFrame(function(){ scroller.scrollTo({left:0,top:0,behavior:'auto'}); });
    }
    function reset(){ applyScale(1,scroller.clientWidth/2,scroller.clientHeight/2,true); }
    function center(node,behavior){ scrollToNode(scroller,node,behavior||graphScrollBehavior(),true); }

    var stored=parseFloat(readValue('zoom'));
    applyScale(Number.isFinite(stored)?stored:1,0,0,false);
    if(zoomIn) zoomIn.addEventListener('click',function(){ zoomBy(1.12); });
    if(zoomOut) zoomOut.addEventListener('click',function(){ zoomBy(1/1.12); });
    if(fitButton) fitButton.addEventListener('click',fit);
    if(resetButton) resetButton.addEventListener('click',reset);

    scroller.addEventListener('wheel',function(event){
      if(event.ctrlKey||event.metaKey) return;
      event.preventDefault();
      if(event.shiftKey){ scroller.scrollLeft+=event.deltaY+event.deltaX; return; }
      if(event.deltaY===0){ scroller.scrollLeft+=event.deltaX; return; }
      var rect=scroller.getBoundingClientRect();
      zoomBy(event.deltaY>0?1/1.1:1.1,event.clientX-rect.left,event.clientY-rect.top);
    },{passive:false});

    var drag=null;
    scroller.addEventListener('pointerdown',function(event){
      if(event.button!==0&&event.button!==1) return;
      if(event.button===0&&event.target&&event.target.closest&&event.target.closest('.graphnodewrap')) return;
      event.preventDefault();
      drag={id:event.pointerId,x:event.clientX,y:event.clientY,left:scroller.scrollLeft,top:scroller.scrollTop};
      scroller.classList.add('is-panning');
      if(scroller.setPointerCapture) scroller.setPointerCapture(event.pointerId);
    });
    scroller.addEventListener('pointermove',function(event){
      if(!drag||event.pointerId!==drag.id) return;
      scroller.scrollLeft=drag.left-(event.clientX-drag.x);
      scroller.scrollTop=drag.top-(event.clientY-drag.y);
    });
    function endDrag(event){
      if(!drag||event.pointerId!==drag.id) return;
      drag=null;
      scroller.classList.remove('is-panning');
    }
    scroller.addEventListener('pointerup',endDrag);
    scroller.addEventListener('pointercancel',endDrag);

    explorer.addEventListener('keydown',function(event){
      if(event.defaultPrevented||event.ctrlKey||event.metaKey||event.altKey) return;
      if(event.target&&event.target.closest&&event.target.closest('dialog')) return;
      if(event.target&&event.target.matches&&event.target.matches('input,select,textarea')) return;
      var key=(event.key||'').toString();
      var node=event.target&&event.target.closest?event.target.closest('.graphnodewrap'):null;
      var visible=nodes.filter(isNodeVisible);
      var next=null;
      if(node&&(key==='ArrowLeft'||key==='ArrowRight'||key==='ArrowUp'||key==='ArrowDown')) next=directionalNode(visible,node,key);
      else if(node&&key==='Home') next=visible[0]||null;
      else if(node&&key==='End') next=visible.length?visible[visible.length-1]:null;
      if(next){
        event.preventDefault();
        setRovingNode(nodes,next);
        next.focus({preventScroll:true});
        activateNode(next);
        return;
      }
      if((event.target===scroller||node)&&(key==='ArrowLeft'||key==='ArrowRight'||key==='ArrowUp'||key==='ArrowDown')){
        event.preventDefault();
        var amount=72;
        if(key==='ArrowLeft') scroller.scrollLeft-=amount;
        if(key==='ArrowRight') scroller.scrollLeft+=amount;
        if(key==='ArrowUp') scroller.scrollTop-=amount;
        if(key==='ArrowDown') scroller.scrollTop+=amount;
        return;
      }
      if((event.target===scroller||node)&&(key==='PageUp'||key==='PageDown')){
        event.preventDefault();
        var page=(event.shiftKey?scroller.clientWidth:scroller.clientHeight)*0.85*(key==='PageUp'?-1:1);
        if(event.shiftKey) scroller.scrollLeft+=page; else scroller.scrollTop+=page;
        return;
      }
      if(key==='+'||key==='='){ event.preventDefault(); zoomBy(1.12); }
      else if(key==='-'){ event.preventDefault(); zoomBy(1/1.12); }
      else if(key==='0'){ event.preventDefault(); reset(); }
      else if(key.toLowerCase()==='f'){ event.preventDefault(); fit(); }
      else if(key.toLowerCase()==='c'){
        var active=activeGraphNode(pane);
        if(active){ event.preventDefault(); center(active); }
      }
      else if(key==='?'&&shortcuts){ event.preventDefault(); shortcuts.open(event.target); }
    });

    if(typeof ResizeObserver==='function'){
      new ResizeObserver(function(){
        if(scale<minimumScale()) applyScale(minimumScale(),0,0,false);
        else updateZoomUi();
      }).observe(scroller);
    }
    return {center:center,fit:fit,reset:reset,getScale:function(){return scale;}};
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
        var viewportController=null;
        setRovingNode(nodes,nodes[0]);

        function rememberAndCenter(node,behavior){
          if(!node) return;
          setRovingNode(nodes,node);
          writeValue('selectedQuest',nodeKey(node));
          updateSelectionContext(explorer,node);
          window.requestAnimationFrame(function(){
            var active=activeGraphNode(pane)||node;
            updateSelectionContext(explorer,active);
            if(viewportController) viewportController.center(active,behavior);
            else scrollToNode(scroller,active,behavior,true);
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
        viewportController=bindGraphViewport(explorer,pane,scroller,nodes,function(node){
          if(!node) return;
          dispatchGraphNodeActivation(node);
        });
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
