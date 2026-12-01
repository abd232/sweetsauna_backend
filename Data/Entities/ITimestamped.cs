namespace backend.Data.Entities;

/// <summary>
/// Mirrors Django's auto_now_add / auto_now fields. AppDbContext sets these on SaveChanges.
/// </summary>
public interface ITimestamped
{
    DateTime CreatedAt { get; set; }
    DateTime UpdatedAt { get; set; }
}
