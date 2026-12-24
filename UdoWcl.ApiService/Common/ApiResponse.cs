namespace UdoWcl.ApiService.Common;

public class ApiResponse<T>
{
    public bool Success { get; set; }
    public T? Data { get; set; }
    public string? ErrorMessage { get; set; }

    public static ApiResponse<T> Ok(T data) => new() { Success = true, Data = data };
    public static ApiResponse<T> Fail(string error) => new() { Success = false, ErrorMessage = error };
}

public class ApiResponse : ApiResponse<object>
{
    public static ApiResponse OkEmpty() => new() { Success = true };
    public static new ApiResponse Fail(string error) => new() { Success = false, ErrorMessage = error };
}
