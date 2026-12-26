using DottoressaIorio.Data;
using DottoressaIorio.Models;
using DottoressaIorio.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DottoressaIorio.App.Repository.Tests.Repositories;

[Trait("Category", "Integration")]
public sealed class PatientSqliteTests
{
    [Fact]
    public async Task SearchAndExport_ShouldKeepNamesakesDistinctAndIgnoreDeletedVisitsAndPatients()
    {
        await using var db = CreateContext();
        var older = PatientBornIn(1970);
        var younger = PatientBornIn(1990);
        var deleted = PatientBornIn(1980);
        deleted.Deleted = true;
        older.Therapies = [Visit(1, "Prima"), Visit(3, "Rimossa", deleted: true)];
        younger.Therapies = [Visit(2, "Seconda")];
        var other = PatientBornIn(2000);
        other.LastName = "Verdi";
        db.AddRange(older, younger, deleted, other);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new PatientRepository(db);
        const string term = "  ROSSI   Nicolò  ";
        var matches = await repository.SearchPatientsAsync(term);
        Assert.Equal([younger.PatientId, older.PatientId], matches.Select(p => p.PatientId));
        Assert.True(await repository.PatientExistsAsync(PatientBornIn(1990)));
        Assert.False(await repository.PatientExistsAsync(PatientBornIn(1980)));
        Assert.False(await repository.PatientExistsAsync(PatientBornIn(1991)));
        Assert.Empty(await repository.SearchPatientsAsync("Nicolò Bianchi"));
        Assert.Equal([younger.PatientId, older.PatientId, other.PatientId],
            (await repository.SearchPatientsAsync("   ")).Select(p => p.PatientId));

        db.ChangeTracker.Clear();
        var export = await repository.SearchPatientsWithTherapiesAsync(term);
        Assert.Collection(export,
            patient => AssertVisit(patient, younger, "Seconda"),
            patient => AssertVisit(patient, older, "Prima"));
    }

    [Fact]
    public async Task Search_ShouldFindExactStoredNameWithUppercaseAccent()
    {
        await using var db = CreateContext();
        var patient = PatientBornIn(1980, "NICOLÒ");
        db.Add(patient);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var matches = await new PatientRepository(db).SearchPatientsAsync("NICOLÒ Rossi");
        Assert.Equal([patient.PatientId], matches.Select(p => p.PatientId));
    }

    [Fact]
    public async Task PatientExists_ShouldRecognizeExactDuplicateWithUppercaseAccent()
    {
        await using var db = CreateContext();
        db.Add(PatientBornIn(1980, "NICOLÒ"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.True(await new PatientRepository(db).PatientExistsAsync(PatientBornIn(1980, "NICOLÒ")));
    }

    private static ApplicationDbContext CreateContext()
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        db.Database.OpenConnection();
        db.Database.EnsureCreated();
        return db;
    }

    private static Patient PatientBornIn(int year, string name = "Nicolò") => new()
    {
        FirstName = name, LastName = "Rossi", DateOfBirth = new DateTime(year, 1, 1)
    };

    private static Therapy Visit(int day, string description, bool deleted = false) => new()
    {
        CreatedDate = new DateTime(2025, 1, day), Description = description, Deleted = deleted
    };

    private static void AssertVisit(Patient actual, Patient expected, string description)
    {
        Assert.Equal(expected.PatientId, actual.PatientId);
        Assert.Equal(expected.DateOfBirth, actual.DateOfBirth);
        var therapy = Assert.Single(actual.Therapies);
        Assert.Equal(expected.PatientId, therapy.PatientId);
        Assert.Equal(description, therapy.Description);
    }
}
