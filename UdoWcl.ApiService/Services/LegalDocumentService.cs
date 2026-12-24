using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class LegalDocumentService(AppDbContext db) : ILegalDocumentService
{
    public async Task<LegalDocumentDto?> GetBySlugAsync(string slug)
    {
        return await db.LegalDocuments
            .Where(l => l.Slug == slug)
            .Select(l => new LegalDocumentDto(l.Id, l.Slug, l.Title, l.HtmlContent, l.Version, l.UpdatedAt))
            .FirstOrDefaultAsync();
    }

    public async Task<LegalDocumentDto> UpsertAsync(string slug, UpsertLegalDocumentRequest request, string updatedByUserId)
    {
        var doc = await db.LegalDocuments.FirstOrDefaultAsync(l => l.Slug == slug);
        if (doc is null)
        {
            doc = new LegalDocument { Slug = slug };
            db.LegalDocuments.Add(doc);
        }

        doc.Title           = request.Title;
        doc.HtmlContent     = request.HtmlContent;
        doc.Version         = request.Version;
        doc.UpdatedByUserId = updatedByUserId;

        await db.SaveChangesAsync();
        return new LegalDocumentDto(doc.Id, doc.Slug, doc.Title, doc.HtmlContent, doc.Version, doc.UpdatedAt);
    }
}
