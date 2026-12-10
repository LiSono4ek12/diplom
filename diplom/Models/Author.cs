namespace diplom.Models;

public class Author
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Bio { get; set; }

    // Привязка к пользователю с ролью Author (null, если автора добавил админ вручную)
    public Guid? UserId { get; set; }
    public ApplicationUser? User { get; set; }

    public ICollection<Book> Books { get; set; } = new List<Book>();
}