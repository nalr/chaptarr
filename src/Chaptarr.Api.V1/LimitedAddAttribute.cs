using System;
using System.Collections.Generic;
using System.Linq;
using Chaptarr.Api.V1.Author;
using Chaptarr.Api.V1.Books;
using Chaptarr.Http.Authentication;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Books;
using NzbDrone.Core.RootFolders;

namespace Chaptarr.Api.V1
{
    /// <summary>
    /// Keeps a limited user's request to adding: known folders only, and nothing that changes what is already there.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class LimitedAddAttribute : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!context.HttpContext.IsLimitedUser())
            {
                return;
            }

            var rootFolders = context.HttpContext.RequestServices.GetRequiredService<IRootFolderService>();

            foreach (var argument in context.ActionArguments.Values)
            {
                if (argument is AuthorImportResource author)
                {
                    RequireConfigured(rootFolders, author.RootFolder, author.AudiobookRootFolderPath, author.EbookRootFolderPath);
                }
                else if (argument is BookResource book)
                {
                    Restrict(book);
                    RequireConfigured(rootFolders, book.Author.RootFolderPath, book.Author.AudiobookRootFolderPath, book.Author.EbookRootFolderPath);
                }
            }
        }

        internal static void Restrict(BookResource book)
        {
            book.Id = 0;
            book.Author ??= new AuthorResource();
            book.Author.Path = null;
            book.Author.AudiobookFolder = null;
            book.Author.EbookFolder = null;

            // Adding a book that exists must not turn its monitoring off. The resource mapper
            // takes AddOptions.MonitorBook from these flags, so they are what has to be set.
            book.Monitored = true;
            book.AudiobookMonitored = null;
            book.EbookMonitored = null;

            // With a mode set, AddBook only monitors an existing book. Without one it overwrites the
            // stored book with the submitted copy, and "all" would monitor the author's whole catalog.
            var options = book.Author.AddOptions ??= new AddAuthorOptions();
            options.AudiobookMonitor ??= options.Monitor ?? MonitorTypes.SpecificBook;
            options.EbookMonitor ??= options.Monitor ?? MonitorTypes.SpecificBook;
        }

        private static void RequireConfigured(IRootFolderService rootFolders, params string[] paths)
        {
            var requested = paths.Where(p => p.IsNotNullOrWhiteSpace()).ToList();

            if (requested.Count == 0)
            {
                return;
            }

            var configured = rootFolders.All();

            if (requested.Any(path => !path.IsPathValid(PathValidationType.AnyOs) || !configured.Any(folder => folder.Path.PathEquals(path))))
            {
                throw new ValidationException(new List<ValidationFailure>
                {
                    new ValidationFailure("RootFolderPath", "Choose one of the configured root folders.")
                });
            }
        }
    }
}
