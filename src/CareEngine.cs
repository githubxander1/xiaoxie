using System;
using System.Linq;
using System.IO;
using System.Web.Script.Serialization;
using System.Collections.Generic;
namespace RestBuddy {
  public sealed class CareProgress {
    public string Day;public DateTime SavedUtc,LastPrompt,Cooldown,Quiet,Feedback;public string LastPrimary;
    public Dictionary<string,double> Effort,Threshold;public Dictionary<string,string> Configured;public Dictionary<string,DateTime> Offered,LastOffered;public Dictionary<string,int> Shown;
  }
  internal sealed class CareEngine {
    private readonly Options options;private readonly Random random;
    private readonly Dictionary<string,double> effort=new Dictionary<string,double>(),threshold=new Dictionary<string,double>();
    private readonly Dictionary<string,DateTime> offered=new Dictionary<string,DateTime>();
    private readonly Dictionary<string,DateTime> lastOffered=new Dictionary<string,DateTime>();
    private readonly Dictionary<string,int> shown=new Dictionary<string,int>();
    internal DateTime QuietUntil=DateTime.MinValue;
    internal DateTime CooldownUntil {get;private set;}
    private DateTime lastPrompt=DateTime.MinValue,feedbackBuffer=DateTime.MinValue;
    private string lastPrimary="";private readonly Dictionary<string,string> configured=new Dictionary<string,string>();
    private string Config(Rule r){return r.Minutes+":"+r.Enabled+":"+options.Frequency;}
    internal int BusyCount;
    internal CareEngine(Options value):this(value,new Random(),DateTime.UtcNow){}
    internal CareEngine(Options value,Random generator,DateTime now){options=value;random=generator;Reset(now);}
    private int Spacing {get{return options.Frequency=="轻声"?20:options.Frequency=="积极"?6:10;}}
    private double Factor {get{return options.Frequency=="轻声"?1.15:options.Frequency=="积极"?0.9:1;}}
    private double Threshold(Rule r){return r.Minutes*60*(r.Key=="eyes"?1:Factor*(0.9+random.NextDouble()*0.2));}
    private void Renew(string key){Rule r=options.Rules.First(x=>x.Key==key);effort[key]=0;shown[key]=0;offered[key]=DateTime.MinValue;lastOffered[key]=DateTime.MinValue;threshold[key]=Threshold(r);configured[key]=Config(r);}
    internal void Reset(DateTime now){foreach(Rule r in options.Rules)Renew(r.Key);CooldownUntil=now.AddMinutes(3);lastPrompt=DateTime.MinValue;feedbackBuffer=DateTime.MinValue;lastPrimary="";BusyCount=0;}
    internal void Reconfigure(){foreach(Rule r in options.Rules){if(!effort.ContainsKey(r.Key))Renew(r.Key);else if(configured[r.Key]!=Config(r)){threshold[r.Key]=Threshold(r);offered[r.Key]=DateTime.MinValue;lastOffered[r.Key]=DateTime.MinValue;shown[r.Key]=0;configured[r.Key]=Config(r);}}}
    internal void AddActive(double seconds){if(seconds<=0||seconds>30)return;foreach(Rule r in options.Rules)if(r.Enabled)effort[r.Key]+=seconds;}
    internal double MinutesFor(string key){return effort.ContainsKey(key)?effort[key]/60:0;}
    internal bool HasDue {get{return options.Rules.Any(r=>r.Enabled&&effort[r.Key]>=threshold[r.Key]);}}
    internal bool HasUrgent(DateTime now){return options.Rules.Any(r=>r.Enabled&&(r.Key=="eyes"||r.Key=="rest")&&effort[r.Key]>=threshold[r.Key]*1.7&&now>=offered[r.Key]);}
    internal void Rest(DateTime now){foreach(string key in new[]{"eyes","posture","rest"})if(effort.ContainsKey(key))Renew(key);CooldownUntil=now.AddMinutes(4);BusyCount=0;}
    internal void ScreenBreak(DateTime now){if(effort.ContainsKey("eyes"))Renew("eyes");ResumeBuffer(now);}
    internal void Drank(DateTime now){Renew("water");CooldownUntil=now.AddMinutes(2);feedbackBuffer=CooldownUntil;BusyCount=0;}
    internal void Completed(string key,DateTime now){if(key=="rest"){Rest(now);feedbackBuffer=now.AddMinutes(2);return;}if(effort.ContainsKey(key))Renew(key);CooldownUntil=now.AddMinutes(2);feedbackBuffer=CooldownUntil;BusyCount=0;}
    internal void ResumeBuffer(DateTime now){if(CooldownUntil<now.AddMinutes(2))CooldownUntil=now.AddMinutes(2);}
    internal void Quiet(DateTime now,int minutes){QuietUntil=now.AddMinutes(minutes);CooldownUntil=QuietUntil;}
    internal void Resume(DateTime now){QuietUntil=DateTime.MinValue;CooldownUntil=now.AddMinutes(2);}
    internal void Busy(DateTime now){BusyCount=Math.Min(4,BusyCount+1);Quiet(now,20+BusyCount*10);}
    // Not answering a bubble is not evidence of resting or asking for an hour of silence.
    internal void Ignored(DateTime now){if(CooldownUntil<now.AddMinutes(2))CooldownUntil=now.AddMinutes(2);}
    internal void Going(DateTime now){Quiet(now,5);}
    private double Priority(string key){return key=="eyes"?0.6:key=="rest"?0.45:0;}
    private double Rank(Rule r,DateTime now){double ratio=effort[r.Key]/threshold[r.Key];return Math.Min(4,lastOffered[r.Key]==DateTime.MinValue?ratio:(now-lastOffered[r.Key]).TotalSeconds/threshold[r.Key])+Priority(r.Key)+(shown[r.Key]==0&&ratio>=1?1.5:0);}
    private Rule PickPrimary(List<Rule> due,DateTime now){
      if(due.Count==0)return null;List<Rule> choices=due.Where(r=>r.Key!=lastPrimary).ToList();if(choices.Count==0)choices=due;
      return choices.OrderByDescending(r=>Rank(r,now)).ThenBy(r=>lastOffered[r.Key]).First();
    }
    internal List<Rule> Suggest(DateTime now){
      if(now<QuietUntil||now<feedbackBuffer)return null;
      Rule eyes=options.Rules.FirstOrDefault(r=>r.Key=="eyes"&&r.Enabled&&effort[r.Key]>=threshold[r.Key]&&now>=offered[r.Key]);
      bool eyeOverdue=eyes!=null&&(offered["eyes"]==DateTime.MinValue?effort["eyes"]>=threshold["eyes"]+120:now>=offered["eyes"].AddMinutes(2));
      bool ordinaryReady=now>=OrdinaryReadyAt();
      if(!ordinaryReady&&!(eyeOverdue&&now>=lastPrompt.AddMinutes(2)))return null;
      Rule primary=PickPrimary(options.Rules.Where(r=>r.Enabled&&effort[r.Key]>=threshold[r.Key]&&now>=offered[r.Key]).ToList(),now);
      if(eyes!=null)primary=eyes;
      if(primary==null)return null;List<Rule> result=new List<Rule>{primary};
      foreach(Rule r in result){shown[r.Key]++;lastOffered[r.Key]=now;offered[r.Key]=now.AddMinutes(r.Key=="eyes"?r.Minutes:Math.Max(5,Math.Min(25,r.Minutes*0.65)));}
      lastPrimary=primary.Key;lastPrompt=now;CooldownUntil=now.AddMinutes(primary.Key=="eyes"?Math.Min(10,Spacing):Spacing);return result;
    }
    private bool Eligible(string key,double ratio,DateTime now){return options.Rules.Any(r=>r.Key==key&&r.Enabled)&&effort[key]>=threshold[key]*ratio&&now>=offered[key];}
    internal void SaveProgress(string folder,DateTime now){try{Directory.CreateDirectory(folder);string file=Path.Combine(folder,"care-progress.json"),temp=file+".tmp";var state=new CareProgress{Day=now.ToLocalTime().ToString("yyyy-MM-dd"),SavedUtc=now,LastPrompt=lastPrompt,Cooldown=CooldownUntil,Quiet=QuietUntil,Feedback=feedbackBuffer,LastPrimary=lastPrimary,Effort=effort,Threshold=threshold,Configured=configured,Offered=offered,LastOffered=lastOffered,Shown=shown};File.WriteAllText(temp,new JavaScriptSerializer().Serialize(state));if(File.Exists(file))File.Replace(temp,file,file+".bak");else File.Move(temp,file);}catch{}}
    internal void LoadProgress(string folder,DateTime now){CareProgress state=null;string file=Path.Combine(folder,"care-progress.json");try{state=new JavaScriptSerializer().Deserialize<CareProgress>(File.ReadAllText(file));}catch{try{state=new JavaScriptSerializer().Deserialize<CareProgress>(File.ReadAllText(file+".bak"));}catch{}}
      if(state==null||state.Day!=now.ToLocalTime().ToString("yyyy-MM-dd")||state.SavedUtc>now||state.Effort==null||state.Threshold==null||state.Configured==null||state.Offered==null||state.LastOffered==null||state.Shown==null)return;
      foreach(Rule r in options.Rules){double seconds,limit;string config;DateTime offer,last;int count;if(state.Effort.TryGetValue(r.Key,out seconds)&&state.Threshold.TryGetValue(r.Key,out limit)&&state.Configured.TryGetValue(r.Key,out config)&&config==Config(r)&&state.Offered.TryGetValue(r.Key,out offer)&&state.LastOffered.TryGetValue(r.Key,out last)&&state.Shown.TryGetValue(r.Key,out count)&&seconds>=0&&seconds<=86400&&limit>0&&limit<=86400){effort[r.Key]=seconds;threshold[r.Key]=limit;offered[r.Key]=offer;lastOffered[r.Key]=last;shown[r.Key]=Math.Max(0,count);}}
      lastPrompt=state.LastPrompt;CooldownUntil=state.Cooldown;QuietUntil=state.Quiet;feedbackBuffer=state.Feedback;lastPrimary=state.LastPrimary??"";
    }
    private DateTime OrdinaryReadyAt(){
      DateTime spacingEnd=lastPrompt.AddMinutes(lastPrimary=="eyes"?Math.Min(10,Spacing):Spacing);
      return CooldownUntil>spacingEnd?CooldownUntil:spacingEnd;
    }
    internal string StatusFor(string key){return StatusFor(key,DateTime.UtcNow);}
    internal string StatusFor(string key,DateTime now){
      Rule rule=options.Rules.First(r=>r.Key==key);
      if(!rule.Enabled)return "已关闭";
      double remaining=threshold[key]-effort[key];
      if(remaining>0)return "累计 "+Math.Floor(MinutesFor(key))+" 分 · 还需 "+Math.Ceiling(remaining/60)+" 分";
      string prefix=shown[key]>0?"已提醒 "+shown[key]+" 次 · ":"已到期 · ";
      if(now<QuietUntil)return prefix+"静默至 "+QuietUntil.ToLocalTime().ToString("HH:mm");
      if(now<offered[key])return prefix+"间隔剩 "+Math.Ceiling((offered[key]-now).TotalMinutes)+" 分";
      DateTime ready=OrdinaryReadyAt();
      if(key=="eyes"){
        DateTime urgent=offered[key]==DateTime.MinValue
          ? now.AddSeconds(Math.Max(0,remaining+120)) : offered[key].AddMinutes(2);
        if(urgent<lastPrompt.AddMinutes(2))urgent=lastPrompt.AddMinutes(2);
        if(urgent<ready)ready=urgent;
      }
      if(ready<feedbackBuffer)ready=feedbackBuffer;
      if(now<ready)return prefix+"冷却 "+Math.Ceiling((ready-now).TotalMinutes)+" 分";
      return prefix+"排队中";
    }
    internal string Report(){
      DateTime now=DateTime.UtcNow;
      return String.Join("\n",options.Rules.Where(r=>r.Enabled).Select(r=>r.Name+"："+StatusFor(r.Key,now)));
    }

  }
}
