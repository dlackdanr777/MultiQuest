using System;
using System.Linq;
namespace MultiQuest_Management;

// The selected control and reviewed rows are one unit. No timer or click count.
internal sealed class BoardSelection31U
{
    private object? button;
    private ClassroomTarget[] rows = Array.Empty<ClassroomTarget>();
    private string[] labels = Array.Empty<string>();
    private bool all;
    internal bool Selected => button != null;

    internal void Clear()
    {
        button=null;
        rows=Array.Empty<ClassroomTarget>();
        labels=Array.Empty<string>();
    }

    internal bool Matches(ClassroomTarget[] scope,bool entire)
    {
        if (!Selected || all!=entire || scope.Length!=rows.Length) return false;
        for(int i=0;i<rows.Length;i++)
            if (!ReferenceEquals(rows[i].Row,scope[i].Row) || !rows[i].MatchesRow() ||
                rows[i].Name!=scope[i].Row.Name ||
                labels[i]!=ClassroomScopeText.RowLabel(scope[i].Row)) return false;
        return true;
    }

    internal ClassroomTarget[]? Press(object source,ClassroomTarget[] scope,bool entire)
    {
        if (!ClassroomScopeText.CanDispatch(scope.Length)) { Clear(); return null; }
        if (ReferenceEquals(source,button) && Matches(scope,entire))
        {
            var result=rows;
            Clear();
            return result;
        }
        button=source;
        rows=scope.ToArray();
        labels=rows.Select(t=>ClassroomScopeText.RowLabel(t.Row)).ToArray();
        all=entire;
        return null;
    }
}
