using UdoWcl.ApiService.DTOs;

namespace UdoWcl.ApiService.Services;

public interface ILegalDocumentService
{
    Task<LegalDocumentDto?> GetBySlugAsync(string slug);
    Task<LegalDocumentDto> UpsertAsync(string slug, UpsertLegalDocumentRequest request, string updatedByUserId);
}
