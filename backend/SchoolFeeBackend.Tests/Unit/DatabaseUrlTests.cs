using Npgsql;
using SchoolFeeBackend.Infrastructure;
using Xunit;

namespace SchoolFeeBackend.Tests.Unit;

public class DatabaseUrlTests
{
    [Fact]
    public void Converts_a_neon_style_url_with_ssl_required()
    {
        var result = DatabaseUrl.ToNpgsqlConnectionString(
            "postgresql://school_owner:p%40ss%3Aword@ep-cool-name-123.ap-southeast-1.aws.neon.tech/schoolcore?sslmode=require&channel_binding=require");

        var builder = new NpgsqlConnectionStringBuilder(result);
        Assert.Equal("ep-cool-name-123.ap-southeast-1.aws.neon.tech", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("schoolcore", builder.Database);
        Assert.Equal("school_owner", builder.Username);
        Assert.Equal("p@ss:word", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Keeps_an_explicit_port_and_defaults_to_ssl_require()
    {
        var builder = new NpgsqlConnectionStringBuilder(
            DatabaseUrl.ToNpgsqlConnectionString("postgres://u:p@db.example.com:6543/app"));

        Assert.Equal(6543, builder.Port);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Honours_sslmode_disable_for_local_databases()
    {
        var builder = new NpgsqlConnectionStringBuilder(
            DatabaseUrl.ToNpgsqlConnectionString("postgresql://u:p@localhost:5432/app?sslmode=disable"));

        Assert.Equal(SslMode.Disable, builder.SslMode);
    }

    [Fact]
    public void Leaves_key_value_connection_strings_unchanged()
    {
        const string value = "Host=localhost;Port=5432;Database=app;Username=u;Password=p";
        Assert.Equal(value, DatabaseUrl.ToNpgsqlConnectionString(value));
    }
}
