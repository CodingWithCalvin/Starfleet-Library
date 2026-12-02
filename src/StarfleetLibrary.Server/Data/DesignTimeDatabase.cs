using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StarfleetLibrary.Server.Data;

// Generating SQL migrations must not require production secrets or start the web host.
public sealed class DesignTimeDatabase : IDesignTimeDbContextFactory<LibraryDatabase>
{
    public LibraryDatabase CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<LibraryDatabase>()
        .UseSqlServer(Environment.GetEnvironmentVariable("ConnectionStrings__Library") ??
            "Server=localhost;Database=StarfleetLibrary;Integrated Security=true;Encrypt=true;").Options);
}
