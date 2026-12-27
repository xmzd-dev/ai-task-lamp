using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

public enum Phase { Offline, Working, Waiting, Error, Done }
public class Signal {
    public string App, Session;
    public Phase Phase;
    public Signal(string app,string session,Phase p) {App=app; Session=session; Phase=p;}
}

// Adapter input is the hook event and its original JSON. Drop user content,
// arguments and tool output immediately. No session text is persisted.
public static class Hooks {
    static string Field(Dictionary<string,object> d,string key) {
        object v;
        return d.TryGetValue(key,out v) ? (v as string ?? "") : "";
    }
    public static Signal Parse(string app,string kind,string json) {
        if(String.IsNullOrEmpty(json) || json.Length>2097152) return null;
        Dictionary<string,object> d;
        try { d=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json); }
        catch(ArgumentException){return null;} catch(InvalidOperationException){return null;}
        if(d==null) return null;
        string id=Field(d,"session_id");
        if(id=="") id=Field(d,"sessionId");
        if(app=="Antigravity") id=Field(d,"conversationId");
        if(id=="" || id.Length>256 || Field(d,"agent_id")!="") return null;
        if(String.IsNullOrEmpty(kind)) kind=Field(d,"hook_event_name");
        if(String.IsNullOrEmpty(kind)) kind=Field(d,"hookEventName");
        string n=Field(d,"notification_type");
        Phase p;
        switch(app) {
        case "Codex": case "DSH": // Already classified by the local readers.
            switch(kind) {
            case "working": p=Phase.Working; break;
            case "waiting": p=Phase.Waiting; break;
            case "error": p=Phase.Error; break;
            case "idle": p=Phase.Done; break;
            case "off": p=Phase.Offline; break;
            default:return null;
            }
            break;
        case "Antigravity":
            var root=Field(d,"rootConversationId");
            if(root!="" && root!=id) return null;
            if(kind=="PreInvocation") p=Phase.Working;
            else if(kind=="Stop") {
                var reason=Field(d,"terminationReason");
                if(reason=="ERROR" || Field(d,"error")!="") p=Phase.Error;
                else if(reason=="USER_CANCELED") p=Phase.Offline;
                else if(!d.ContainsKey("fullyIdle") || !(d["fullyIdle"] is bool)) return null;
                else if(!(bool)d["fullyIdle"]) p=Phase.Working;
                else if(reason=="MAX_INVOCATIONS" || reason=="MAX_FORCED_INVOCATIONS" ||
                        reason=="MAX_TOKEN_BUDGET_EXCEEDED") p=Phase.Error;
                else if(reason=="NO_TOOL_CALL" || reason=="TERMINAL_STEP_TYPE" ||
                        reason=="INJECTED_RESPONSE") p=Phase.Done;
                else return null;
            } else return null;
            break;
        case "Gemini CLI":
            if(kind=="BeforeAgent" || kind=="BeforeModel" || kind=="AfterTool") p=Phase.Working;
            else if(kind=="Notification" && n=="ToolPermission") p=Phase.Waiting;
            else if(kind=="AfterAgent") p=Phase.Done;
            else if(kind=="SessionEnd") p=Phase.Offline;
            else return null;
            break;
        case "Claude Code":
            if(kind=="UserPromptSubmit" || kind=="PostToolUse" || kind=="PostToolUseFailure") p=Phase.Working;
            else if(kind=="PermissionRequest" || (kind=="Notification" && n=="permission_prompt") ||
                    (kind=="PreToolUse" && Field(d,"tool_name")=="AskUserQuestion")) p=Phase.Waiting;
            else if(kind=="StopFailure") p=Phase.Error;
            else if(kind=="Stop") p=Phase.Done;
            else if(kind=="SessionEnd" || kind=="Interrupt") p=Phase.Offline;
            else return null;
            break;
        case "Copilot CLI":
            switch(kind) {
            case "userPromptSubmitted": case "UserPromptSubmit": case "postToolUse": case "PostToolUse":
                p=Phase.Working;break;
            case "notification": case "Notification":
                if(n!="permission_prompt" && n!="elicitation_dialog") return null;
                p=Phase.Waiting;break;
            case "errorOccurred": case "ErrorOccurred":
                if(!object.Equals(Get(d,"recoverable"),false)) return null;
                p=Phase.Error; break;
            case "agentStop": case "Stop": p=Phase.Done;break;
            case "sessionEnd": case "SessionEnd": p=Phase.Offline;break;
            default:return null;
            }
            break;
        default:return null;
        }
        return new Signal(app,id,p);
    }
    static object Get(Dictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)?v:null;}
}
