using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure.Spartan;

/// <summary>
/// Keeps the pictures rendered models share (<see cref="SpartanModelPictures"/>) once each: takes them out of a render's files as
/// they are kept, and out of the files kept before, a few a run; and lets go of those nothing shows any more.
/// </summary>
public sealed class SpartanPictureStore(GrifballContext context, TimeProvider time) : ISpartanPictures
{
    /// <summary>What a rendered model is kept as.</summary>
    internal const string ModelType = "model/gltf-binary";

    public Task<SpartanModelPicture?> GetAsync(string id, CancellationToken ct)
        => context.SpartanPictures.AsNoTracking().Where(p => p.Id == id).Select(p => new SpartanModelPicture(p.Id, p.ContentType, p.Content)).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Adds a new file, its shared pictures apart, to what the caller saves. The pictures not known yet are saved here:
    /// call it in the transaction the file is saved in.
    /// </summary>
    public async Task KeepAsync(UserSpartanFile file, CancellationToken ct)
    {
        await SplitAsync(file, ct);
        context.UserSpartanFiles.Add(file);
    }

    /// <summary>
    /// Splits up to <paramref name="most"/> of the files kept before models shared their pictures. How many. Each is saved by
    /// itself, whole or not at all, so it can stop after any and go on later.
    /// </summary>
    public async Task<int> SplitOldFilesAsync(int most, CancellationToken ct)
    {
        // One at a time: a model is tens of megabytes
        var split = 0;
        while (split < most)
        {
            var next = await context.UserSpartanFiles.AsNoTracking().Where(f => !f.PicturesShared && f.ContentType == ModelType)
                .OrderBy(f => f.UserId).ThenBy(f => f.Name).Select(f => new { f.UserId, f.Name }).FirstOrDefaultAsync(ct);
            if (next is null || await ContentAsync(next.UserId, next.Name, ct) is not { } content)
                break;
            var file = new UserSpartanFile { UserId = next.UserId, Name = next.Name, ContentType = ModelType, Content = content };
            context.UserSpartanFiles.Attach(file);
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            await SplitAsync(file, ct);
            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            Forget(file);
            split++;
        }
        return split;
    }

    /// <summary>A file's bytes, read as a stream: SQL Server's client takes many times as long over a value of tens of megabytes asked for whole.</summary>
    private async Task<byte[]?> ContentAsync(int userId, string name, CancellationToken ct)
    {
        await using var stored = await BlobStreams.OpenAsync(context, context.UserSpartanFiles.AsNoTracking().Where(f => f.UserId == userId && f.Name == name).Select(f => f.Content), ct);
        if (stored is null)
            return null;
        using var whole = new MemoryStream();
        await stored.Content.CopyToAsync(whole, ct);
        return whole.ToArray();
    }

    /// <summary>Deletes the pictures no file shows, and none has for <see cref="SpartanPicture.KeptUnused"/>. How many.</summary>
    public Task<int> LetGoOfUnusedAsync(CancellationToken ct)
    {
        var before = time.GetUtcNow().UtcDateTime - SpartanPicture.KeptUnused;
        return context.SpartanPictures
            .Where(p => p.NamedAt < before && !context.UserSpartanFiles.Any(f => f.Pictures.Any(n => n.PictureId == p.Id)))
            .ExecuteDeleteAsync(ct);
    }

    private async Task SplitAsync(UserSpartanFile file, CancellationToken ct)
    {
        file.PicturesShared = true;
        if (file.ContentType != ModelType)
            return;
        var (content, pictures) = SpartanModelPictures.Split(file.Content);
        if (pictures.Count == 0)
            return;
        var now = time.GetUtcNow().UtcDateTime;
        var ids = pictures.Select(p => p.Id).ToList();
        var known = await context.SpartanPictures.Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct);
        await context.SpartanPictures.Where(p => ids.Contains(p.Id)).ExecuteUpdateAsync(u => u.SetProperty(p => p.NamedAt, now), ct);
        var added = pictures.ExceptBy(known, p => p.Id).Select(p => SpartanPicture.Of(p.Content, p.ContentType, now)).ToList();
        context.SpartanPictures.AddRange(added);
        await context.SaveChangesAsync(ct);
        foreach (var picture in added)
            context.Entry(picture).State = EntityState.Detached;
        file.Content = content;
        foreach (var id in ids)
            file.Pictures.Add(new UserSpartanFilePicture { UserId = file.UserId, Name = file.Name, PictureId = id });
    }

    private void Forget(UserSpartanFile file)
    {
        foreach (var named in file.Pictures.ToList())
            context.Entry(named).State = EntityState.Detached;
        context.Entry(file).State = EntityState.Detached;
    }
}
