using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class CompanyService(AppDbContext db) : ICompanyService
{
    public async Task<IEnumerable<CompanyDto>> GetAllAsync()
    {
        return await db.Companies
            .OrderBy(c => c.Name)
            .Select(c => new CompanyDto(
                c.Id, c.Name, c.VatNumber, c.Email, c.Phone,
                c.LogoUrl, c.ProgramName, c.IsActive,
                c.Stores.Count))
            .ToListAsync();
    }

    public async Task<CompanyDto?> GetByIdAsync(int id)
    {
        return await db.Companies
            .Where(c => c.Id == id)
            .Select(c => new CompanyDto(
                c.Id, c.Name, c.VatNumber, c.Email, c.Phone,
                c.LogoUrl, c.ProgramName, c.IsActive,
                c.Stores.Count))
            .FirstOrDefaultAsync();
    }

    public async Task<CompanyDto> CreateAsync(CreateCompanyRequest request)
    {
        var company = new Company
        {
            Name            = request.Name,
            VatNumber       = request.VatNumber,
            Email           = request.Email,
            Phone           = request.Phone,
            LogoUrl         = request.LogoUrl,
            ProgramName     = request.ProgramName,
            PrimaryColour   = request.PrimaryColour,
            SecondaryColour = request.SecondaryColour,
            IsActive        = true
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return new CompanyDto(company.Id, company.Name, company.VatNumber,
            company.Email, company.Phone, company.LogoUrl,
            company.ProgramName, company.IsActive, 0);
    }

    public async Task UpdateAsync(int id, CreateCompanyRequest request)
    {
        var company = await db.Companies.FindAsync(id)
            ?? throw new KeyNotFoundException($"Company {id} not found");
        company.Name            = request.Name;
        company.VatNumber       = request.VatNumber;
        company.Email           = request.Email;
        company.Phone           = request.Phone;
        company.LogoUrl         = request.LogoUrl;
        company.ProgramName     = request.ProgramName;
        company.PrimaryColour   = request.PrimaryColour;
        company.SecondaryColour = request.SecondaryColour;
        await db.SaveChangesAsync();
    }

    public async Task DeactivateAsync(int id)
    {
        var company = await db.Companies.FindAsync(id)
            ?? throw new KeyNotFoundException($"Company {id} not found");
        company.IsActive = false;
        await db.SaveChangesAsync();
    }

    public async Task<SupportInfoDto?> GetSupportInfoAsync(int id)
    {
        return await db.Companies
            .Where(c => c.Id == id)
            .Select(c => new SupportInfoDto(c.Email, c.Phone))
            .FirstOrDefaultAsync();
    }

    public async Task UpdateSupportInfoAsync(int id, UpdateSupportInfoRequest request)
    {
        var company = await db.Companies.FindAsync(id)
            ?? throw new KeyNotFoundException($"Company {id} not found");
        company.Email = request.Email;
        company.Phone = request.Phone;
        await db.SaveChangesAsync();
    }
}
