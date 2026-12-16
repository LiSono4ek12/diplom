using diplom.Models;
using Microsoft.EntityFrameworkCore;

namespace diplom.Data;

public static class DbInitializer
{
    public static async Task SeedAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await context.Database.MigrateAsync();

        // 1. Тестовые пользователи (Admin, 2 Authors, 2 Buyers)
        var adminEmail = "admin@bookstore.test";
        var author1Email = "author1@bookstore.test";
        var author2Email = "author2@bookstore.test";
        var buyer1Email = "buyer1@bookstore.test";
        var buyer2Email = "buyer2@bookstore.test";

        if (!await context.Users.AnyAsync(u => u.Email == adminEmail))
        {
            context.Users.Add(new ApplicationUser
            {
                Id = Guid.NewGuid(),
                Email = adminEmail,
                FirstName = "Олександр",
                LastName = "Адміністратор",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin123!"),
                Role = "Admin",
                EmailConfirmed = true
            });
        }

        var author1User = await context.Users.FirstOrDefaultAsync(u => u.Email == author1Email);
        if (author1User == null)
        {
            author1User = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                Email = author1Email,
                FirstName = "Тарас",
                LastName = "Коваленко",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Author123!"),
                Role = "Author",
                EmailConfirmed = true
            };
            context.Users.Add(author1User);
        }

        var author2User = await context.Users.FirstOrDefaultAsync(u => u.Email == author2Email);
        if (author2User == null)
        {
            author2User = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                Email = author2Email,
                FirstName = "Олена",
                LastName = "Мельник",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Author123!"),
                Role = "Author",
                EmailConfirmed = true
            };
            context.Users.Add(author2User);
        }

        var buyer1User = await context.Users.FirstOrDefaultAsync(u => u.Email == buyer1Email);
        if (buyer1User == null)
        {
            buyer1User = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                Email = buyer1Email,
                FirstName = "Іван",
                LastName = "Покупець",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Buyer123!"),
                Role = "User",
                EmailConfirmed = true
            };
            context.Users.Add(buyer1User);
        }

        var buyer2User = await context.Users.FirstOrDefaultAsync(u => u.Email == buyer2Email);
        if (buyer2User == null)
        {
            buyer2User = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                Email = buyer2Email,
                FirstName = "Марія",
                LastName = "Клієнт",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Buyer123!"),
                Role = "User",
                EmailConfirmed = true
            };
            context.Users.Add(buyer2User);
        }

        await context.SaveChangesAsync();

        // 2. Профили авторов, привязанные к author1 и author2
        var author1Profile = await context.Authors.FirstOrDefaultAsync(a => a.UserId == author1User.Id);
        if (author1Profile == null)
        {
            author1Profile = new Author
            {
                FirstName = author1User.FirstName,
                LastName = author1User.LastName,
                Bio = "Автор технічної літератури та довідників з .NET",
                UserId = author1User.Id
            };
            context.Authors.Add(author1Profile);
        }

        var author2Profile = await context.Authors.FirstOrDefaultAsync(a => a.UserId == author2User.Id);
        if (author2Profile == null)
        {
            author2Profile = new Author
            {
                FirstName = author2User.FirstName,
                LastName = author2User.LastName,
                Bio = "Авторка сучасної української прози та фантастики",
                UserId = author2User.Id
            };
            context.Authors.Add(author2Profile);
        }

        // 3. Категории
        if (!await context.Categories.AnyAsync())
        {
            context.Categories.AddRange(
                new Category { Name = "Програмування", Description = "Розробка ПЗ, архітектура та бази даних" },
                new Category { Name = "Фантастика", Description = "Наукова фантастика та фентезі" },
                new Category { Name = "Класика", Description = "Класична світова та українська література" }
            );
        }

        await context.SaveChangesAsync();

        // 4. Демо-книги обоих авторов
        if (!await context.Books.AnyAsync())
        {
            var progCategory = await context.Categories.FirstAsync(c => c.Name == "Програмування");
            var sciFiCategory = await context.Categories.FirstAsync(c => c.Name == "Фантастика");

            context.Books.AddRange(
                new Book
                {
                    Title = "Архітектура ASP.NET Core на практиці",
                    Description = "Посібник зі створення надійних Web API та роботи з транзакціями.",
                    Price = 450.00m,
                    StockQuantity = 10,
                    CategoryId = progCategory.Id,
                    AuthorId = author1Profile.Id
                },
                new Book
                {
                    Title = "Колекційне видання: Останній примірник",
                    Description = "Рідкісна книга зі складом 1 шт. для перевірки конкурентного замовлення.",
                    Price = 600.00m,
                    StockQuantity = 1,
                    CategoryId = progCategory.Id,
                    AuthorId = author1Profile.Id
                },
                new Book
                {
                    Title = "Хроніки Карпатського обрію",
                    Description = "Пригодницький науково-фантастичний роман.",
                    Price = 320.00m,
                    StockQuantity = 7,
                    CategoryId = sciFiCategory.Id,
                    AuthorId = author2Profile.Id
                }
            );

            await context.SaveChangesAsync();
        }

        // 5. Сохранённые адреса для buyer1
        if (!await context.UserAddresses.AnyAsync(a => a.UserId == buyer1User.Id))
        {
            context.UserAddresses.AddRange(
                new UserAddress
                {
                    UserId = buyer1User.Id,
                    Title = "Дім",
                    RecipientName = "Коваленко Іван Петрович",
                    Phone = "+380501112233",
                    City = "Ужгород",
                    StreetAddress = "вул. Корзо, 12, кв. 4",
                    PostalCode = "88000",
                    IsDefault = true
                },
                new UserAddress
                {
                    UserId = buyer1User.Id,
                    Title = "Нова Пошта №3",
                    RecipientName = "Коваленко Іван Петрович",
                    Phone = "+380501112233",
                    City = "Харків",
                    StreetAddress = "Відділення Нової Пошти №3",
                    PostalCode = "61000",
                    IsDefault = false
                }
            );

            await context.SaveChangesAsync();
        }
    }
}