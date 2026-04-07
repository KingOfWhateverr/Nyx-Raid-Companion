namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

/// <summary>
/// Header height measurement used by sticky QuestBoard panes.
/// </summary>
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
