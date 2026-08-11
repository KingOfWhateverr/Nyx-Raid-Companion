namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

internal static class QuestBoardItemsAllocationScript
{
    internal const string Value = """
(function(root){
  'use strict';
  function number(value,fallback){if(value===null||typeof value==='undefined'||value==='')return fallback;var parsed=Number(value);return Number.isFinite(parsed)?parsed:fallback;}
  function text(value){return (value||'').toString();}
  function isHandIn(type){var value=text(type).toLowerCase();return value==='handoveritem'||value==='itemhandover'||value==='itemdelivery';}
  function outstanding(quantity,questStatus,objectiveState,progressCurrent,progressKnown,objectiveType){
    var required=Math.max(0,number(quantity,0));
    if(number(questStatus,-1)===4||number(objectiveState,-1)===0) return 0;
    if(!isHandIn(objectiveType)||!progressKnown) return required;
    return Math.max(0,required-Math.max(0,number(progressCurrent,0)));
  }
  function progressCredit(quantity,questStatus,objectiveState,progressCurrent,progressKnown,objectiveType){
    var required=Math.max(0,number(quantity,0));
    if(number(questStatus,-1)===4||number(objectiveState,-1)===0||isHandIn(objectiveType)||!progressKnown)return 0;
    return Math.min(required,Math.max(0,number(progressCurrent,0)));
  }
  function templateSet(requirement){
    var set={};var ids=(requirement&&requirement.templateIds)||[];
    for(var i=0;i<ids.length;i++){var id=text(ids[i]).trim().toLowerCase();if(id)set[id]=true;}
    return set;
  }
  function matchesQualifiers(requirement,stack){
    var ids=requirement._templateSet||(requirement._templateSet=templateSet(requirement));
    if(!ids[text(stack&&stack.templateId).trim().toLowerCase()]) return false;
    var dogtag=number(requirement.dogtagLevel,0);
    if(dogtag>0&&number(stack.dogtagLevel,-1)<dogtag) return false;
    var hasMin=requirement.minDurability!==null&&typeof requirement.minDurability!=='undefined'&&text(requirement.minDurability)!=='';
    var hasMax=requirement.maxDurability!==null&&typeof requirement.maxDurability!=='undefined'&&text(requirement.maxDurability)!=='';
    if(hasMin||hasMax){
      var durability=number(stack.durabilityPercent,NaN);
      if(!Number.isFinite(durability)) return false;
      if(hasMin&&durability<number(requirement.minDurability,0)) return false;
      if(hasMax&&durability>number(requirement.maxDurability,100)) return false;
    }
    if(requirement.isEncoded===true&&stack.isEncoded!==true) return false;
    return true;
  }
  function canAllocate(requirement,stack){return matchesQualifiers(requirement,stack)&&(!requirement.foundInRaid||stack.foundInRaid===true);}
  function qualifierScore(requirement){
    var score=0;
    if(number(requirement.dogtagLevel,0)>0)score++;
    if(requirement.minDurability!==null&&typeof requirement.minDurability!=='undefined'&&text(requirement.minDurability)!=='')score++;
    if(requirement.maxDurability!==null&&typeof requirement.maxDurability!=='undefined'&&text(requirement.maxDurability)!=='')score++;
    if(requirement.isEncoded===true)score++;
    return score;
  }
  function compareText(left,right){left=text(left);right=text(right);return left<right?-1:(left>right?1:0);}
  function boolRank(value){return value===true?2:(value===false?1:0);}
  function stackSort(a,b,preferNonFir){
    if(preferNonFir&&a.stack.foundInRaid!==b.stack.foundInRaid)return a.stack.foundInRaid?1:-1;
    var templateCompare=compareText(a.stack.templateId,b.stack.templateId);if(templateCompare)return templateCompare;
    var dogCompare=number(a.stack.dogtagLevel,-1)-number(b.stack.dogtagLevel,-1);if(dogCompare)return dogCompare;
    var durabilityCompare=number(a.stack.durabilityPercent,-1)-number(b.stack.durabilityPercent,-1);if(durabilityCompare)return durabilityCompare;
    var encodedCompare=boolRank(a.stack.isEncoded)-boolRank(b.stack.isEncoded);if(encodedCompare)return encodedCompare;
    return a.index-b.index;
  }
  function allocate(requirements,stacks){
    var inventory=[];
    for(var i=0;i<(stacks||[]).length;i++){
      var stack=stacks[i]||{};var count=Math.max(0,number(stack.count,0));
      if(count>0)inventory.push({stack:stack,remaining:count,index:i});
    }
    var work=[];var results={};
    for(var r=0;r<(requirements||[]).length;r++){
      var requirement=requirements[r]||{};var key=text(requirement.key);if(!key)continue;
      requirement._templateSet=templateSet(requirement);
      var required=Math.max(0,number(requirement.required,0));var owned=0;var firOwned=0;var eligibleBuckets=0;
      for(var s=0;s<inventory.length;s++){
        if(matchesQualifiers(requirement,inventory[s].stack)){
          owned+=inventory[s].remaining;
          if(inventory[s].stack.foundInRaid===true)firOwned+=inventory[s].remaining;
          if(canAllocate(requirement,inventory[s].stack))eligibleBuckets++;
        }
      }
      var handInRequired=Math.min(required,Math.max(0,number(requirement.handInRequired,required)));
      var findRequired=Math.max(0,required-handInRequired);
      var credit=Math.min(findRequired,Math.max(0,number(requirement.progressCredit,0)));
      results[key]={required:required,owned:owned,foundInRaid:firOwned,allocated:0,remaining:required,handInRequired:handInRequired,progressCredit:credit};
      work.push({requirement:requirement,key:key,required:required,eligibleBuckets:eligibleBuckets,sourceOrder:r});
    }
    work.sort(function(a,b){
      if(!!a.requirement.foundInRaid!==!!b.requirement.foundInRaid)return a.requirement.foundInRaid?-1:1;
      if(a.eligibleBuckets!==b.eligibleBuckets)return a.eligibleBuckets-b.eligibleBuckets;
      var scoreCompare=qualifierScore(b.requirement)-qualifierScore(a.requirement);if(scoreCompare)return scoreCompare;
      var aTemplates=Object.keys(a.requirement._templateSet).length;var bTemplates=Object.keys(b.requirement._templateSet).length;
      if(aTemplates!==bTemplates)return aTemplates-bTemplates;
      var orderCompare=number(a.requirement.order,a.sourceOrder)-number(b.requirement.order,b.sourceOrder);if(orderCompare)return orderCompare;
      return compareText(a.key,b.key);
    });
    for(var w=0;w<work.length;w++){
      var current=work[w];var need=current.required;var candidates=[];
      for(var c=0;c<inventory.length;c++){if(inventory[c].remaining>0&&canAllocate(current.requirement,inventory[c].stack))candidates.push(inventory[c]);}
      candidates.sort(function(a,b){return stackSort(a,b,!current.requirement.foundInRaid);});
      for(var x=0;x<candidates.length&&need>0;x++){
        var take=Math.min(need,candidates[x].remaining);candidates[x].remaining-=take;need-=take;results[current.key].allocated+=take;
      }
      var result=results[current.key];
      var handInSatisfied=Math.min(result.handInRequired,result.allocated);
      var findRequired=Math.max(0,result.required-result.handInRequired);
      var findInventory=Math.min(findRequired,Math.max(0,result.allocated-handInSatisfied));
      var findSatisfied=Math.max(result.progressCredit,findInventory);
      result.remaining=Math.max(0,result.required-handInSatisfied-findSatisfied);
    }
    return results;
  }
  root.QbItemsAllocation={isHandIn:isHandIn,outstanding:outstanding,progressCredit:progressCredit,allocate:allocate,matchesQualifiers:matchesQualifiers};
}(typeof globalThis!=='undefined'?globalThis:this));
""";
}
