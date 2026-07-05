namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

internal static class QuestBoardHeaderOffsetScript
{
    internal const string Value = """
(function(){
            function setHeaderOffset(){
              var h=document.querySelector('header');
              if(!h) return;
              document.documentElement.style.setProperty('--qbhdr', h.getBoundingClientRect().height+'px');
            }
            setHeaderOffset();
            window.addEventListener('resize', setHeaderOffset);
            }());
""";
}
