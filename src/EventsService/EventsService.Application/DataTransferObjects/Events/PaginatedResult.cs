namespace EventsService.Application.DataTransferObjects.Events
{
    public sealed record PaginatedResult<T>
    {
        public required IReadOnlyList<T> Items { get; init; }
        public required int TotalCount { get; init; }
        public required int Page { get; init; }
        public required int PageSize { get; init; }
        public int ItemsCount => Items.Count;
    }
}
