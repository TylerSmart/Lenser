namespace App.Core.Applications;

public static class ApplicationFilterHelper
{
    public static IReadOnlyList<Guid>? Normalize(
        Guid? applicationId,
        IReadOnlyList<Guid>? applicationIds
    )
    {
        if (!applicationId.HasValue && (applicationIds is null || applicationIds.Count == 0))
        {
            return null;
        }

        var set = new List<Guid>();
        if (applicationId.HasValue && applicationId.Value != Guid.Empty)
        {
            set.Add(applicationId.Value);
        }

        if (applicationIds is not null)
        {
            foreach (var id in applicationIds)
            {
                if (id != Guid.Empty && !set.Contains(id))
                {
                    set.Add(id);
                }
            }
        }

        return set.Count > 0 ? set : null;
    }
}
