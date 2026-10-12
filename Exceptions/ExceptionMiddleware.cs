using Microsoft.AspNetCore.Mvc;
using states.Exceptions.Funnels;
using states.Exceptions.MassActions;
using states.Services;
using static states.Exceptions.Funnels.FunnelExceptions;

namespace states.Exceptions
{
    public class ExceptionMiddleware
    {
        private readonly RequestDelegate next;
        private readonly ILogger<ExceptionMiddleware> logger;

        public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
        {
            this.next = next;
            this.logger = logger;
        }

        public async Task Invoke(HttpContext context)
        {
            try
            {
                await next(context);
            }
            catch (OperationCanceledException)
            {
                // Клиент закрыл соединение — это НЕ ошибка сервера
                return;
            }
            catch (Exception ex)
            {
                // Ошибки клиента (валидация, не найдено) — ожидаемые отказы, не сбои сервиса.
                logger.Log(LogLevelFor(ex), ex, "Unhandled exception");

                if (context.Response.HasStarted)
                {
                    logger.LogWarning("Response already started, cannot write problem details");
                    return;
                }

                var problem = ToProblemDetails(ex, context);

                context.Response.Clear();
                context.Response.StatusCode = problem.Status ?? 500;
                context.Response.ContentType = "application/problem+json";

                await context.Response.WriteAsJsonAsync(problem);
            }
        }

        private static LogLevel LogLevelFor(Exception ex) => ex switch
        {
            DomainException => LogLevel.Warning,
            KeyNotFoundException => LogLevel.Warning,
            // Ручная блокировка/разблокировка лида: бот ещё не поднялся или Telegram отказал —
            // ожидаемые отказы, оператор просто повторит.
            BotNotRunningException => LogLevel.Warning,
            TelegramActionException => LogLevel.Warning,
            _ => LogLevel.Error
        };

        private static ProblemDetails ToProblemDetails(Exception ex, HttpContext ctx)
        {
            return ex switch
            {
                FlowValidationException fv => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/400",
                    Title = "Bad Request",
                    Status = 400,
                    Detail = fv.Message,
                    Instance = ctx.Request.Path
                },

                FunnelValidationException fnv => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/400",
                    Title = "Bad Request",
                    Status = 400,
                    Detail = fnv.Message,
                    Instance = ctx.Request.Path
                },

                FolderValidationException fdv => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/400",
                    Title = "Bad Request",
                    Status = 400,
                    Detail = fdv.Message,
                    Instance = ctx.Request.Path
                },

                SpaceScopeValidationException sv => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/400",
                    Title = "Bad Request",
                    Status = 400,
                    Detail = sv.Message,
                    Instance = ctx.Request.Path
                },

                TgEngineRejectedException tr => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/400",
                    Title = "Bad Request",
                    Status = 400,
                    Detail = tr.Message,
                    Instance = ctx.Request.Path
                },

                MassActionValidationException mav => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/400",
                    Title = "Bad Request",
                    Status = 400,
                    Detail = mav.Message,
                    Instance = ctx.Request.Path
                },

                MassActionConflictException mac => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/409",
                    Title = "Conflict",
                    Status = 409,
                    Detail = mac.Message,
                    Instance = ctx.Request.Path
                },

                FunnelNameConflictException nc => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/409",
                    Title = "Conflict",
                    Status = 409,
                    Detail = nc.Message,
                    Instance = ctx.Request.Path
                },

                FolderImportConflictException fc => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/409",
                    Title = "Conflict",
                    Status = 409,
                    Detail = fc.Message,
                    Instance = ctx.Request.Path
                },

                // Ручная блокировка/разблокировка: рантайм бота в tgengine не поднят.
                // Тот же контракт, что у самого tgengine (409 + code=BOT_NOT_RUNNING) —
                // клиент понимает «подожди и повтори».
                BotNotRunningException bnr => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/409",
                    Title = "Conflict",
                    Status = 409,
                    Detail = bnr.Message,
                    Instance = ctx.Request.Path,
                    Extensions = { ["code"] = "BOT_NOT_RUNNING" }
                },

                // Ручная блокировка/разблокировка: Telegram отказал (FLOOD_WAIT и т.п.).
                // Статус лида не изменился; 422 — повтор того же запроса сразу бессмысленен.
                TelegramActionException ta => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/422",
                    Title = "Telegram rejected the operation",
                    Status = 422,
                    Detail = ta.Message,
                    Instance = ctx.Request.Path,
                    Extensions = { ["telegramErrorCode"] = ta.Code }
                },

                // Апп-сервисы states кидают его для отсутствующих воронок/флоу/лидов.
                KeyNotFoundException kn => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/404",
                    Title = "Not Found",
                    Status = 404,
                    Detail = kn.Message,
                    Instance = ctx.Request.Path
                },

                _ => new ProblemDetails
                {
                    Type = "https://httpstatuses.com/500",
                    Title = "Internal Server Error",
                    Status = 500,
                    Detail = "Unexpected error",
                    Instance = ctx.Request.Path
                }
            };
        }
    }
}
