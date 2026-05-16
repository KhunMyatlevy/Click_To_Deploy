using Code2Deploy_HelperAPI.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace Code2Deploy_HelperAPI.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        // This DbSet directly links your code to the Applications table in SQL Server
        public DbSet<Application> Applications { get; set; }
    }
}