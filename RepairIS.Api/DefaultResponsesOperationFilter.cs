using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

public class DefaultResponsesOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        // Проверяем наличие [Authorize] на методе или классе
        var hasAuthorize =
            context.MethodInfo.GetCustomAttributes(true).OfType<AuthorizeAttribute>().Any() ||
            (context.MethodInfo.DeclaringType?.GetCustomAttributes(true)
                .OfType<AuthorizeAttribute>().Any() ?? false);

        if (hasAuthorize)
        {
            AddProblem(operation, "401", "Не авторизован (нет/просрочен JWT)");
            AddProblem(operation, "403", "Доступ запрещён (недостаточно прав)");
        }

        // 404 — если в маршруте есть параметр {id}
        if (context.ApiDescription.RelativePath?.Contains('{') == true)
            AddProblem(operation, "404", "Ресурс не найден");

        // 400 / 500 — почти для всех
        AddProblem(operation, "400", "Ошибка валидации (problem+json)");
        AddProblem(operation, "500", "Внутренняя ошибка сервера (problem+json)");

        // 409 — для POST/PUT/PATCH (конфликты, недопустимые переходы)
        var method = context.ApiDescription.HttpMethod?.ToUpper();
        if (method is "POST" or "PUT" or "PATCH")
            AddProblem(operation, "409", "Конфликт: дубликат или недопустимое состояние");
    }

    private static void AddProblem(OpenApiOperation operation, string code, string description)
    {
        if (operation.Responses.ContainsKey(code)) return;

        operation.Responses[code] = new OpenApiResponse
        {
            Description = description,
            Content =
            {
                ["application/problem+json"] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchema
                    {
                        Type = "object",
                        Properties = new Dictionary<string, OpenApiSchema>
                        {
                            ["type"]    = new() { Type = "string" },
                            ["title"]   = new() { Type = "string" },
                            ["status"]  = new() { Type = "integer" },
                            ["detail"]  = new() { Type = "string" },
                            ["errors"]  = new() { Type = "object" }
                        }
                    }
                }
            }
        };
    }
}
