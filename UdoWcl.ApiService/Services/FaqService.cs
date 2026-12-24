using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class FaqService(AppDbContext db) : IFaqService
{
    public async Task<IEnumerable<FaqItemDto>> GetByCompanyAsync(int companyId)
    {
        return await db.FaqItems
            .Where(f => f.CompanyId == companyId && f.IsActive)
            .OrderBy(f => f.SortOrder)
            .Select(f => new FaqItemDto(f.Id, f.Question, f.Answer, f.SortOrder, f.IsActive))
            .ToListAsync();
    }

    public async Task<FaqItemDto> CreateAsync(int companyId, CreateFaqItemRequest request, string createdByUserId)
    {
        var item = new FaqItem
        {
            CompanyId = companyId,
            Question = request.Question,
            Answer = request.Answer,
            SortOrder = request.SortOrder,
            IsActive = request.IsActive
        };
        db.FaqItems.Add(item);
        await db.SaveChangesAsync();
        return new FaqItemDto(item.Id, item.Question, item.Answer, item.SortOrder, item.IsActive);
    }

    public async Task UpdateAsync(int companyId, int id, UpdateFaqItemRequest request, string updatedByUserId)
    {
        var item = await db.FaqItems.FirstOrDefaultAsync(f => f.Id == id && f.CompanyId == companyId);
        if (item is null) throw new KeyNotFoundException("Faq not found");
        item.Question = request.Question;
        item.Answer = request.Answer;
        item.SortOrder = request.SortOrder;
        item.IsActive = request.IsActive;
        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int companyId, int id)
    {
        var item = await db.FaqItems.FirstOrDefaultAsync(f => f.Id == id && f.CompanyId == companyId);
        if (item is null) throw new KeyNotFoundException("Faq not found");
        db.FaqItems.Remove(item);
        await db.SaveChangesAsync();
    }
}
