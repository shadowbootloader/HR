using System.Reflection;
using Microsoft.Data.SqlClient;

namespace HR.Tests;

internal static class SqlExceptionFactory
{
    public static SqlException Create(int number, string message)
    {
        var assembly = typeof(SqlException).Assembly;
        var errorType = assembly.GetType("Microsoft.Data.SqlClient.SqlError", throwOnError: true)!;
        var collectionType = assembly.GetType("Microsoft.Data.SqlClient.SqlErrorCollection", throwOnError: true)!;
        var errorConstructor = errorType.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(constructor =>
            {
                var parameters = constructor.GetParameters();
                return parameters.Length == 9 && parameters[7].ParameterType == typeof(int);
            });
        var error = errorConstructor.Invoke(
        [
            number,
            (byte)1,
            (byte)14,
            "server",
            message,
            "procedure",
            1,
            0,
            null
        ]);
        var collection = Activator.CreateInstance(collectionType, nonPublic: true)!;
        collectionType.GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(collection, [error]);
        return (SqlException)typeof(SqlException)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method =>
            {
                var parameters = method.GetParameters();
                return method.Name == "CreateException"
                    && parameters.Length == 2
                    && parameters[0].ParameterType == collectionType
                    && parameters[1].ParameterType == typeof(string);
            })
            .Invoke(null, [collection, "16.0.0"])!;
    }
}
