namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

/// <summary>
/// Cross-page quest display preference synchronization.
/// </summary>
internal static class QuestBoardPreferenceScript
{
    internal const string Value = """
(function(){
            var questIdKey='qb:showQuestIds';
            var questIdCls='qb-show-quest-ids';
            var questTypeKey='qb:showQuestType';
            var hideQuestTypeCls='qb-hide-quest-type';
            function applyQuestIds(v){ document.body.classList.toggle(questIdCls, !!v); }
            function applyQuestType(v){ document.body.classList.toggle(hideQuestTypeCls, !v); }
            var questIdsVal=null; var questTypeVal=null;
            try{ questIdsVal=localStorage.getItem(questIdKey); questTypeVal=localStorage.getItem(questTypeKey); }catch(e){}
            applyQuestIds(questIdsVal==='1');
            applyQuestType(questTypeVal!=='0');
            window.addEventListener('storage', function(e){
              if(!e) return;
              if(e.key===questIdKey) applyQuestIds(e.newValue==='1');
              if(e.key===questTypeKey) applyQuestType(e.newValue!=='0');
            });
            }());
""";
}
