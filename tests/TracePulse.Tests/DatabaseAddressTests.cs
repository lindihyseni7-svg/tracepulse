using TracePulse.Api.Data;
using Npgsql;

namespace TracePulse.Tests;

public class DatabaseAddressTests
{
    [Fact]
    public void Reads_the_address_that_a_provider_shows()
    {
        var read = new NpgsqlConnectionStringBuilder(DatabaseAddress.Read(" \"postgresql://owner:p%40ss;word@ep-one-pooler.eu.example.com/shop?sslmode=require&channel_binding=require\" "));
        Assert.Equal(("ep-one.eu.example.com", 5432, "shop", "owner", "p@ss;word", SslMode.Require), (read.Host, read.Port, read.Database, read.Username, read.Password, read.SslMode));
    }

    [Theory]
    [InlineData("Host=localhost;Database=shop")]
    [InlineData(null)]
    public void Leaves_other_texts_as_they_are(string? text) => Assert.Equal(text, DatabaseAddress.Read(text));

    [Fact]
    public void Doesnt_write_the_password_into_the_log()
    {
        var problem = Assert.Throws<InvalidOperationException>(() => DatabaseAddress.Read("postgresql://owner:secret@host"));
        Assert.DoesNotContain("secret", problem.Message);
    }
}
