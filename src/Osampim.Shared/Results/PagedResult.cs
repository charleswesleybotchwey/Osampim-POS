namespace Osampim.Shared.Results;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record PageRequest(int Page = 1, int PageSize = 50)
{
    public int Skip => (Math.Max(Page, 1) - 1) * Clamp();
    public int Take => Clamp();
    private int Clamp() => Math.Clamp(PageSize, 1, 500);
}
