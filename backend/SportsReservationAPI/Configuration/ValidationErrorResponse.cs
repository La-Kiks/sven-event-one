using Microsoft.AspNetCore.Mvc;

namespace SportsReservationAPI.Configuration
{
    // Single place that shapes every model-validation 400 (wired as the
    // [ApiController] InvalidModelStateResponseFactory in Program.cs), so it
    // matches the rest of the API: { error: "<French message>" }.
    //
    // Two sources can fail a request before the action runs:
    // - the FluentValidation validators (Models/**/*Validator.cs), whose messages
    //   are written in French and are returned as-is (the first one);
    // - the framework itself (malformed JSON, wrong value type, empty body, bad
    //   route/query value), whose messages are English and technical. Those are
    //   recognised by their key — a JSON path ("$..."), the empty key used for a
    //   missing body, or an action parameter name — and replaced by one generic
    //   French message.
    // DataAnnotations validation is disabled (see Program.cs), so no other source
    // can add an English message under a property key.
    public static class ValidationErrorResponse
    {
        public const string MalformedRequestMessage =
            "La requête est invalide. Vérifiez les informations saisies et réessayez.";

        public static IActionResult Create(ActionContext context)
        {
            var parameterNames = context.ActionDescriptor.Parameters
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var failed = context.ModelState
                .Where(entry => entry.Value is { Errors.Count: > 0 })
                .ToList();

            var isMalformed = failed.Any(entry =>
                entry.Key.Length == 0
                || entry.Key.StartsWith('$')
                || parameterNames.Contains(entry.Key)
                || entry.Value!.Errors.Any(e => e.Exception != null));

            var message = isMalformed
                ? MalformedRequestMessage
                : failed
                    .SelectMany(entry => entry.Value!.Errors)
                    .Select(e => e.ErrorMessage)
                    .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))
                  ?? MalformedRequestMessage;

            return new BadRequestObjectResult(new { error = message });
        }
    }
}
