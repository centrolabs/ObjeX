using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Diagnostics;
using ObjeX.Api.Endpoints.S3Endpoints;
using ObjeX.Api.Middleware;

namespace ObjeX.Api.S3;

/// <summary>
/// The S3 API as a self-contained request pipeline, mounted in front of the UI pipeline.
/// Every request that arrives on the S3 port is handled here and never reaches the UI middleware
/// (status-code redirects, cookie auth, Blazor). Routing inside is independent of the UI routing,
/// so S3 routes are invisible on the UI port and UI routes are invisible on the S3 port.
/// </summary>
public static class S3Pipeline
{
    /// <summary>S3 clients live on other origins (browser SDKs, presigned POST forms), so the S3 port is fully open to CORS.</summary>
    public static IServiceCollection AddS3Api(this IServiceCollection services)
    {
        services.AddCors(options => options.AddPolicy("S3", policy =>
            policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader().WithExposedHeaders("ETag")));
        return services;
    }

    /// <summary>POST Object forms only: bounded by Storage:MaxUploadBytes, else 5 GiB (the AWS POST limit), not by the 128 MB form default.</summary>
    public static FormOptions PostObjectFormOptions(long? maxUploadBytes) =>
        new() { MultipartBodyLengthLimit = maxUploadBytes ?? 5L * 1024 * 1024 * 1024 };

    private const string InvalidArgumentMessage = "A request parameter has an invalid value.";

    public static (string Code, string Message, int Status) ErrorFor(Exception? error) => error switch
    {
        InvalidDataException => (S3Errors.IncompleteBody, "The request body is not a complete aws-chunked stream.", StatusCodes.Status400BadRequest),
        // Kestrel's MaxRequestBodySize (Storage:MaxUploadBytes); a 4xx, so SDKs do not send the body again.
        BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => (S3Errors.EntityTooLarge,
            "Your proposed upload exceeds the maximum allowed size.", StatusCodes.Status400BadRequest),
        // Development throws on a parameter that does not bind (?download=abc); elsewhere it is the bare 400 handled below.
        BadHttpRequestException { StatusCode: StatusCodes.Status400BadRequest } => (S3Errors.InvalidArgument, InvalidArgumentMessage, StatusCodes.Status400BadRequest),
        // A row whose blob is gone.
        FileNotFoundException => (S3Errors.NoSuchKey, "The specified key does not exist.", StatusCodes.Status404NotFound),
        _ => (S3Errors.InternalError, "We encountered an internal error. Please try again.", StatusCodes.Status500InternalServerError),
    };

    public static WebApplication UseS3Api(this WebApplication app, int s3Port)
    {
        // A fresh ApplicationBuilder has its own endpoint route builder. Branching off `app`
        // would share the global one and let UI endpoints match inside this pipeline.
        var s3 = new ApplicationBuilder(app.Services, ((IApplicationBuilder)app).ServerFeatures);

        s3.UseExceptionHandler(errors => errors.Run(ctx =>
        {
            var (code, message, status) = ErrorFor(ctx.Features.Get<IExceptionHandlerFeature>()?.Error);
            return S3Xml.WriteErrorAsync(ctx, code, message, status);
        }));

        s3.Use((ctx, next) =>
        {
            ctx.Response.Headers[S3Xml.RequestIdHeader] = ctx.TraceIdentifier;
            return next(ctx);
        });
        s3.UseCors("S3");
        s3.UseMiddleware<SigV4AuthMiddleware>();
        s3.Use((ctx, next) => S3Subresources.UnsupportedFields(ctx.Request.Headers) is { } error ? error.ExecuteAsync(ctx) : next(ctx));

        // Results.File answers a failed precondition or an unsatisfiable range with a bare status code,
        // and so does parameter binding for a value it cannot parse. The endpoints' own 400s have started a body.
        s3.Use(async (ctx, next) =>
        {
            await next(ctx);
            if (ctx.Response.HasStarted || HttpMethods.IsHead(ctx.Request.Method))
                return;

            var (code, message) = ctx.Response.StatusCode switch
            {
                StatusCodes.Status400BadRequest => (S3Errors.InvalidArgument, InvalidArgumentMessage),
                StatusCodes.Status412PreconditionFailed => (S3Errors.PreconditionFailed, "At least one of the preconditions you specified did not hold."),
                StatusCodes.Status416RangeNotSatisfiable => (S3Errors.InvalidRange, "The requested range is not satisfiable."),
                _ => (null, null),
            };
            if (code is null)
                return;

            ctx.Response.ContentLength = null;
            await S3Xml.WriteErrorAsync(ctx, code, message!, ctx.Response.StatusCode);
        });

        s3.UseRouting();
        s3.UseAuthorization();
        s3.UseEndpoints(endpoints =>
        {
            var group = endpoints.MapGroup("/").RequireAuthorization();
            group.MapS3BucketEndpoints();
            group.MapS3ObjectEndpoints();
            group.MapS3MultipartEndpoints();
            group.MapS3PostObjectEndpoints();
        });

        // Nothing on the S3 port ever answers with HTML or an empty body.
        s3.Run(ctx => S3Xml.WriteErrorAsync(ctx, S3Errors.NoSuchKey,
            "The specified resource does not exist.", StatusCodes.Status404NotFound));

        var pipeline = s3.Build();

        app.Use(async (ctx, next) =>
        {
            if (ctx.Connection.LocalPort == s3Port)
                await pipeline(ctx);
            else
                await next(ctx);
        });

        return app;
    }
}
