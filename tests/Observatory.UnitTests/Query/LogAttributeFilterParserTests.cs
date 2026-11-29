using Observatory.Api.Contracts;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class LogAttributeFilterParserTests
{
    [Fact]
    public void Parses_multi_value_and_numeric_filters()
    {
        var result = LogAttributeFilterParser.Parse(
            """
            [
              {"key":"http.request.method","operator":"eq","values":["GET","POST"]},
              {"key":"http.response.status_code","operator":">=","values":["400"]}
            ]
            """);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(2, result.Value!.Count);
        Assert.Equal(["GET", "POST"], result.Value[0].Values);
        Assert.Equal("gte", result.Value[1].Operator);
    }

    [Fact]
    public void Legacy_key_and_value_remain_supported()
    {
        var result = LogAttributeFilterParser.Parse(null, "http.method", "POST");

        Assert.True(result.IsSuccess, result.Message);
        var filter = Assert.Single(result.Value!);
        Assert.Equal("http.method", filter.Key);
        Assert.Equal("eq", filter.Operator);
        Assert.Equal(["POST"], filter.Values);
    }

    [Fact]
    public void Rejects_duplicate_keys_and_invalid_numeric_values()
    {
        var duplicate = LogAttributeFilterParser.Parse(
            """
            [
              {"key":"http.method","operator":"eq","values":["GET"]},
              {"key":"HTTP.METHOD","operator":"eq","values":["POST"]}
            ]
            """);
        var invalidNumber = LogAttributeFilterParser.Parse(
            """[{"key":"duration","operator":"gt","values":["slow"]}]""");

        Assert.False(duplicate.IsSuccess);
        Assert.Equal(BusinessCodes.InvalidRequest, duplicate.Code);
        Assert.False(invalidNumber.IsSuccess);
    }
}
