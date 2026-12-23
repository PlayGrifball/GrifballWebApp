using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Halo;

public class MatchFilmConfiguration : IEntityTypeConfiguration<MatchFilm>
{
    /// <summary>A state the model knows (<see cref="MatchFilmState"/>).</summary>
    public static readonly string KnownState = $"State IN ({string.Join(", ", Enum.GetValues<MatchFilmState>().Select(s => (int)s))})";
    /// <summary>A replay state the model knows (<see cref="MatchReplayState"/>).</summary>
    public static readonly string KnownReplayState = $"ReplayState IN ({string.Join(", ", Enum.GetValues<MatchReplayState>().Select(s => (int)s))})";

    public void Configure(EntityTypeBuilder<MatchFilm> entity)
    {
        // Bookkeeping of the film job (like UserSpartanRenders): rewritten on every try, no history kept
        entity.ToTable("MatchFilms", "Infinite", tb =>
        {
            tb.HasCheckConstraint("CK_Infinite_MatchFilms_KnownState", KnownState);
            tb.HasCheckConstraint("CK_Infinite_MatchFilms_KnownReplayState", KnownReplayState);
        });
        entity.HasKey(e => e.MatchID);
        // The match's own ID
        entity.Property(e => e.MatchID).ValueGeneratedNever();
        entity.Property(e => e.Error).HasMaxLength(MatchFilm.MaxErrorLength);
        entity.Property(e => e.ReplayError).HasMaxLength(MatchFilm.MaxErrorLength);
        entity.Property(e => e.Decoder).HasMaxLength(MatchFilm.MaxDecoderLength);
        entity.HasOne(e => e.Match)
            .WithOne()
            .HasForeignKey<MatchFilm>(e => e.MatchID)
            .OnDelete(DeleteBehavior.Cascade);
        // The job's two questions: which failed fetches are due, and which saved films the decoder in use hasn't tried
        entity.HasIndex(e => new { e.State, e.RetryAfter });
        entity.HasIndex(e => new { e.State, e.Decoder });
    }
}

public class MatchFilmChunkConfiguration : IEntityTypeConfiguration<MatchFilmChunk>
{
    public void Configure(EntityTypeBuilder<MatchFilmChunk> entity)
    {
        // Whole downloaded files that never change: no history kept
        entity.ToTable("MatchFilmChunks", "Infinite");
        entity.HasKey(e => new { e.MatchID, e.Index });
        entity.HasOne(e => e.Film)
            .WithMany(f => f.Chunks)
            .HasForeignKey(e => e.MatchID)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class MatchReplayConfiguration : IEntityTypeConfiguration<MatchReplay>
{
    public void Configure(EntityTypeBuilder<MatchReplay> entity)
    {
        // A whole file, replaced when a newer decoder reads the film again: no history kept
        entity.ToTable("MatchReplays", "Infinite");
        entity.HasKey(e => e.MatchID);
        entity.Property(e => e.MatchID).ValueGeneratedNever();
        entity.Property(e => e.Court).HasMaxLength(MatchReplay.MaxCourtLength);
        // The job's question: which map's court is already read (another replay on the same map has it)
        entity.HasIndex(e => new { e.MapAssetID, e.MapVersionID });
        entity.HasOne(e => e.Film)
            .WithOne(f => f.Replay)
            .HasForeignKey<MatchReplay>(e => e.MatchID)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class MapCourtModelConfiguration : IEntityTypeConfiguration<MapCourtModel>
{
    /// <summary>A state the model knows (<see cref="MapCourtModelState"/>).</summary>
    public static readonly string KnownState = $"State IN ({string.Join(", ", Enum.GetValues<MapCourtModelState>().Select(s => (int)s))})";

    public void Configure(EntityTypeBuilder<MapCourtModel> entity)
    {
        // Bookkeeping of the film job: rewritten as the render goes, no history kept
        entity.ToTable("MapCourtModels", "Infinite", tb => tb.HasCheckConstraint("CK_Infinite_MapCourtModels_KnownState", KnownState));
        entity.HasKey(e => new { e.MapAssetID, e.MapVersionID });
        entity.Property(e => e.RenderID).HasMaxLength(MapCourtModel.MaxRenderIDLength);
        entity.Property(e => e.Error).HasMaxLength(MapCourtModel.MaxErrorLength);
        entity.Property(e => e.Recipe).HasMaxLength(MapCourtModel.MaxRecipeLength);
    }
}

public class MapCourtModelPriorityConfiguration : IEntityTypeConfiguration<MapCourtModelPriority>
{
    public void Configure(EntityTypeBuilder<MapCourtModelPriority> entity)
    {
        // The film job's queue: an ask is deleted once its model is asked for, no history kept
        entity.ToTable("MapCourtModelPriorities", "Infinite");
        entity.HasKey(e => new { e.MapAssetID, e.MapVersionID });
    }
}

public class MapInfoConfiguration : IEntityTypeConfiguration<MapInfo>
{
    public void Configure(EntityTypeBuilder<MapInfo> entity)
    {
        // What Halo's map service said last: rewritten when asked again, no history kept
        entity.ToTable("MapInfos", "Infinite");
        entity.Property(e => e.AssetID).HasColumnName("MapAssetID");
        entity.Property(e => e.VersionID).HasColumnName("MapVersionID");
        UgcInfoConfiguration.Configure(entity);
        entity.Ignore(e => e.ThumbnailUrl);
    }
}

public class ModeInfoConfiguration : IEntityTypeConfiguration<ModeInfo>
{
    public void Configure(EntityTypeBuilder<ModeInfo> entity)
    {
        // What Halo's UGC discovery said last of a game mode's version: rewritten when asked again, no history kept
        entity.ToTable("ModeInfos", "Infinite");
        entity.Property(e => e.AssetID).HasColumnName("ModeAssetID");
        entity.Property(e => e.VersionID).HasColumnName("ModeVersionID");
        UgcInfoConfiguration.Configure(entity);
    }
}

/// <summary>What every kind of <see cref="UgcInfo"/> maps the same way.</summary>
public static class UgcInfoConfiguration
{
    public static void Configure<TInfo>(EntityTypeBuilder<TInfo> entity) where TInfo : UgcInfo
    {
        entity.HasKey(e => new { e.AssetID, e.VersionID });
        entity.Property(e => e.Name).HasMaxLength(UgcInfo.MaxNameLength);
        entity.Property(e => e.Description).HasMaxLength(UgcInfo.MaxDescriptionLength);
        entity.Property(e => e.Author).HasMaxLength(UgcInfo.MaxAuthorLength);
        entity.Property(e => e.Error).HasMaxLength(UgcInfo.MaxErrorLength);
        entity.Ignore(e => e.IsLatest);
        entity.Ignore(e => e.AuthorXuid);
        entity.Ignore(e => e.WaypointUrl);
    }
}

public class MapCourtModelFileConfiguration : IEntityTypeConfiguration<MapCourtModelFile>
{
    public void Configure(EntityTypeBuilder<MapCourtModelFile> entity)
    {
        // A whole file, replaced when the model is rendered again: no history kept
        entity.ToTable("MapCourtModelFiles", "Infinite");
        entity.HasKey(e => new { e.MapAssetID, e.MapVersionID });
        entity.HasOne(e => e.Model)
            .WithOne(m => m.File)
            .HasForeignKey<MapCourtModelFile>(e => new { e.MapAssetID, e.MapVersionID })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class MapFileConfiguration : IEntityTypeConfiguration<MapFile>
{
    public void Configure(EntityTypeBuilder<MapFile> entity)
    {
        // A version's whole file, kept once and never changed: no history kept
        entity.ToTable("MapFiles", "Infinite");
        entity.HasKey(e => new { e.MapAssetID, e.MapVersionID });
    }
}

public class SpartanClipsConfiguration : IEntityTypeConfiguration<SpartanClips>
{
    /// <summary>A state the clips know (<see cref="SpartanClipsState"/>).</summary>
    public static readonly string KnownState = $"State IN ({string.Join(", ", Enum.GetValues<SpartanClipsState>().Select(s => (int)s))})";

    public void Configure(EntityTypeBuilder<SpartanClips> entity)
    {
        // Bookkeeping of the clips job: rewritten as the render service gives its files, no history kept
        entity.ToTable("SpartanClips", "Infinite", tb => tb.HasCheckConstraint("CK_Infinite_SpartanClips_KnownState", KnownState));
        entity.HasKey(e => e.WeaponClass);
        entity.Property(e => e.WeaponClass).HasMaxLength(SpartanClips.MaxWeaponClassLength).ValueGeneratedNever();
        entity.Property(e => e.ContentHash).HasMaxLength(SpartanClips.MaxHashLength);
        entity.Property(e => e.RendererETag).HasMaxLength(SpartanClips.MaxETagLength);
        entity.Property(e => e.Error).HasMaxLength(SpartanClips.MaxErrorLength);
    }
}

public class SpartanClipsFileConfiguration : IEntityTypeConfiguration<SpartanClipsFile>
{
    public void Configure(EntityTypeBuilder<SpartanClipsFile> entity)
    {
        // A whole file, replaced when the render service gives a newer one: no history kept
        entity.ToTable("SpartanClipFiles", "Infinite");
        entity.HasKey(e => e.WeaponClass);
        entity.Property(e => e.WeaponClass).HasMaxLength(SpartanClips.MaxWeaponClassLength).ValueGeneratedNever();
        entity.HasOne(e => e.Clips)
            .WithOne(c => c.File)
            .HasForeignKey<SpartanClipsFile>(e => e.WeaponClass)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
