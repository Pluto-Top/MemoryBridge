using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

public sealed partial class MemoryService
{
    private EntryDocument Editable(JsonObject p, out EntryStateRecord state)
    {
        var doc = RequireCurrentEntry(JsonHelp.RequiredString(p,"ref",64), JsonHelp.RequiredString(p,"if_updated_at",64),
            out state, out var m);
        if (m.ConflictState == "open" || InDispute(m.Id))
            throw new ProtocolException(ResultCodes.StateConflict);
        return doc;
    }

    private JsonObject Revise(string id, JsonObject p)
    {
        JsonHelp.CheckKeys(p,"ref","if_updated_at","body","speaker","subject","client","category","sensitivity");
        var doc = Editable(p, out var state);
        var m = doc.Meta.Clone();
        if (m.Lifecycle != "active") throw new ProtocolException(ResultCodes.StateConflict);
        var body = RequireBody(p);
        m.Speaker = JsonHelp.RequiredString(p,"speaker",128);
        m.Subject = JsonHelp.RequiredString(p,"subject",128);
        m.Provenance.Client = JsonHelp.RequiredString(p,"client",128);
        if (!FieldRules.IsSafeText(m.Provenance.Client,128) || m.Provenance.Client.Any(char.IsControl))
            throw new ProtocolException(ResultCodes.InvalidParams);
        if (m.Kind == "memory")
        {
            m.Category = JsonHelp.RequiredString(p,"category",32);
            if (m.Category == "inference" || m.Source == "inference")
                throw new ProtocolException(ResultCodes.InvalidParams);
            m.Sensitivity = JsonHelp.RequiredString(p,"sensitivity",16);
            m.Supersedes = [doc.Meta.Ref];
            m.Confirmation = "pending";
            m.ConfirmedBy = m.ConfirmedAt = null;
        }
        else if (body != doc.Body)
        {
            // Original quotes are immutable. Only their attribution can be corrected.
            throw new ProtocolException(ResultCodes.InvalidParams);
        }
        m.SharingScope = "private";
        m.Version++;
        m.ContentHash = Hashing.ContentHash(body);
        m.UpdatedAt = NextUpdatedAt(m.UpdatedAt);
        if (!MarkdownFormat.Validate(m)) throw new ProtocolException(ResultCodes.InvalidParams);
        PersistReplacement(state,doc,new EntryDocument { Meta=m, Body=body },m.UpdatedAt);
        InvalidatePreviewsFor(m.Id);
        AuditEvent("desktop",id,"save",ResultCodes.VersionCreated,_clockNow(),[m.Ref]);
        return Ok(id,ResultCodes.VersionCreated,new JsonObject { ["ref"]=m.Ref, ["updated_at"]=m.UpdatedAt });
    }

    private void SetState(EntryDocument doc, string lifecycle, string conflict)
    {
        var m = doc.Meta;
        m.Lifecycle = lifecycle;
        m.ConflictState = conflict;
        m.SharingScope = "private";
        m.Confirmation = "pending";
        m.ConfirmedAt = m.ConfirmedBy = null;
        m.UpdatedAt = NextUpdatedAt(m.UpdatedAt);
        if (!MarkdownFormat.Validate(m)) throw new ProtocolException(ResultCodes.InvalidParams);
        InvalidatePreviewsFor(m.Id);
        _grantPreviews.Clear();
        PersistMetadataUpdate(doc);
    }

    private JsonObject Lifecycle(string id, JsonObject p)
    {
        JsonHelp.CheckKeys(p,"ref","if_updated_at","lifecycle");
        var doc = Editable(p, out _);
        var m = doc.Meta;
        string action = JsonHelp.RequiredString(p,"lifecycle",16);
        if (m.Kind!="memory" || !(action=="voided" && m.Lifecycle=="active" || action=="active" && m.Lifecycle=="retracted"))
            throw new ProtocolException(ResultCodes.StateConflict);
        SetState(doc,action=="voided" ? "retracted":"active","none");
        var code = action=="voided" ? "VOIDED":"RESTORED";
        AuditEvent("desktop",id,"lifecycle",code,_clockNow(),[m.Ref]);
        return Ok(id,code,new JsonObject { ["ref"]=m.Ref, ["updated_at"]=m.UpdatedAt });
    }

    // A persisted pair is the recovery journal. Both sides stay private if an edit is interrupted.
    private List<(string a,string b)> Pairs()
    {
        using var db=Policy.OpenReadOnly();
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT a,b FROM disputes";
        using var r=cmd.ExecuteReader();
        List<(string,string)> pairs=[];
        while(r.Read()) pairs.Add((r.GetString(0),r.GetString(1)));
        return pairs;
    }

    private bool InDispute(string key) => Pairs().Any(x=>x.a==key || x.b==key);

    private void PairChange(string a,string b,bool add)
    {
        using var db=Policy.OpenWrite();
        using var cmd=db.CreateCommand();
        cmd.CommandText=add ? "INSERT INTO disputes(a,b) VALUES(@a,@b)" : "DELETE FROM disputes WHERE a=@a AND b=@b";
        cmd.Parameters.AddWithValue("@a",a);
        cmd.Parameters.AddWithValue("@b",b);
        cmd.ExecuteNonQuery();
    }

    private EntryDocument? Live(string key)
    {
        var state=Policy.GetCurrentEntryState(key);
        if (state==null || state.State!="ok" || Policy.HasBlockingPurge(key) || Policy.GetDeletion(key)!=null) return null;
        return ReadCurrentDocument(state);
    }

    private void RecoverDisputes()
    {
        foreach (var (a,b) in Pairs())
        {
            var left=Live(a);
            var right=Live(b);
            var keep=left!=null && right!=null;
            foreach (var doc in new[]{left,right})
                if (doc!=null && (!keep || doc.Meta.ConflictState!="open" || doc.Meta.SharingScope!="private"))
                    SetState(doc,"active",keep?"open":"none");
            if (!keep && !Policy.HasBlockingPurge(a) && !Policy.HasBlockingPurge(b)) PairChange(a,b,false);
        }
    }

    private JsonObject Dispute(string id,JsonObject p)
    {
        JsonHelp.CheckKeys(p,"ref","if_updated_at","other","other_time");
        var left=Editable(p,out _);
        var right=RequireCurrentEntry(JsonHelp.RequiredString(p,"other",64),JsonHelp.RequiredString(p,"other_time",64),out _,out var m);
        if (left.Meta.Kind!="memory" || m.Kind!="memory" || left.Meta.Id==m.Id || InDispute(m.Id) ||
            left.Meta.Lifecycle!="active" || m.Lifecycle!="active" || m.ConflictState!="none" ||
            left.Meta.Subject!=m.Subject || m.Subject=="unknown")
            throw new ProtocolException(ResultCodes.StateConflict);
        PairChange(left.Meta.Id,m.Id,true);
        SetState(left,"active","open");
        SetState(right,"active","open");
        AuditEvent("desktop",id,"dispute","DISPUTE_OPEN",_clockNow(),[left.Meta.Ref,m.Ref]);
        return Data(id,new JsonObject{["left"]=left.Meta.Ref,["right"]=m.Ref});
    }

    private JsonObject Resolve(string id,JsonObject p)
    {
        JsonHelp.CheckKeys(p,"ref","if_updated_at","other","other_time","keep");
        var left=RequireCurrentEntry(JsonHelp.RequiredString(p,"ref",64),JsonHelp.RequiredString(p,"if_updated_at",64),out _,out var l);
        var right=RequireCurrentEntry(JsonHelp.RequiredString(p,"other",64),JsonHelp.RequiredString(p,"other_time",64),out _,out var r);
        var keep=JsonHelp.RequiredString(p,"keep",16);
        if (keep is not ("left" or "right" or "both") || l.ConflictState!="open" || r.ConflictState!="open")
            throw new ProtocolException(ResultCodes.StateConflict);
        var pair=Pairs().SingleOrDefault(x=>(x.a==l.Id && x.b==r.Id)||(x.a==r.Id && x.b==l.Id));
        if (pair==default) throw new ProtocolException(ResultCodes.StateConflict);
        SetState(left,keep=="right"?"retracted":"active","none");
        SetState(right,keep=="left"?"retracted":"active","none");
        PairChange(pair.a,pair.b,false);
        AuditEvent("desktop",id,"dispute","DISPUTE_RESOLVED",_clockNow(),[l.Ref,r.Ref]);
        return Data(id,new JsonObject{["keep"]=keep});
    }

    private JsonObject Candidate(string id,JsonObject p)
    {
        JsonHelp.CheckKeys(p,"ref","if_updated_at","body","category","subject");
        var source = Editable(p,out _);
        var body = RequireBody(p);
        var subject = JsonHelp.RequiredString(p,"subject",128);
        var cat = JsonHelp.RequiredString(p,"category",32);
        if (source.Meta.Kind!="collection" || !source.Body.Contains(body,StringComparison.Ordinal) ||
            cat=="inference") throw new ProtocolException(ResultCodes.InvalidParams);
        foreach (var st in Policy.ListCurrentEntryStates())
        {
            var m=st.Meta();
            if (m.Kind!="memory" || !m.DerivedFrom.Contains(source.Meta.Ref) || st.State!="ok" ||
                Policy.HasBlockingPurge(m.Id) || Policy.GetDeletion(m.Id)!=null) continue;
            if (ReadCurrentDocument(st).Body==body)
                return Data(id,new JsonObject{["ref"]=m.Ref,["duplicate"]=true});
        }
        return HandleMemoryCreate(id,new JsonObject {
            ["body"]=body, ["subject"]=subject, ["category"]=cat,
            ["derived_from"]=new JsonArray(source.Meta.Ref)
        });
    }
}
