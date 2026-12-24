using UdoWcl.MobileApp.Services;

namespace UdoWcl.Tests.Fakes;

public class FakeContentInteractionApi : IContentInteractionApi
{
    public List<List<RecordInteractionRequest>> Batches { get; } = [];
    public int CallCount => Batches.Count;
    public ApiResult<object> Result { get; set; } = ApiResult<object>.Success(new object());

    public Task<ApiResult<object>> RecordContentInteractionsAsync(
        int companyId, List<RecordInteractionRequest> interactions, CancellationToken ct = default)
    {
        Batches.Add(interactions);
        return Task.FromResult(Result);
    }
}
