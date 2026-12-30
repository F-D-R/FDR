using FDR.Tools.Library;
using Microsoft.ML.OnnxRuntime;

namespace FDR.Tuning
{
    // The AI model that Rate uses, for the tool's pages, whether or not Rate has it turned on. It stays open after the first photo, as opening it takes
    // a while, and is opened again when the settings or its files change.
    public sealed class ModelSource : IDisposable
    {
        private readonly ConfigService configService;
        private readonly Platform platform;
        private readonly GraphicsCards? graphicsCards;
        private readonly SemaphoreSlim looking = new(1);
        private (AiModelState State, bool UsesGraphicsCard, AiModelSession Session)? opened;

        internal ModelSource(ConfigService configService, Platform platform, GraphicsCards? graphicsCards)
        {
            this.configService = configService;
            this.platform = platform;
            this.graphicsCards = graphicsCards;
        }

        // One photo at a time. One that isn't needed any more doesn't wait for its turn.
        internal async Task<T> Look<T>(Func<AiModelSession, T> look, CancellationToken token)
        {
            await looking.WaitAsync(token);
            try
            {
                return look(Open());
            }
            catch (OnnxRuntimeException exception)
            {
                throw new InvalidDataException($"The AI model failed: {exception.Message.Trim()}", exception);
            }
            finally
            {
                looking.Release();
            }
        }

        private AiModelSession Open()
        {
            var settings = configService.Current.RateSettings.AiModel;
            var state = AiModel.Check(platform, settings.Folder);
            if (opened is { } current && current.State == state && current.UsesGraphicsCard == settings.UseGraphicsCard) return current.Session;
            opened?.Session.Dispose();
            opened = null;
            var usable = AiModel.CheckBeforeUse(platform, settings.Folder);
            if (usable.Type != AiModelStateType.Installed) throw new InvalidDataException(usable.Type == AiModelStateType.NotInstalled ? $"The AI model isn't installed in {usable.Folder}" : $"The AI model can't be used: {usable.Reason}");
            var session = AiModelSession.Open(platform, usable, settings.UseGraphicsCard ? graphicsCards : null, null, CancellationToken.None);
            opened = (state, settings.UseGraphicsCard, session);
            return session;
        }

        public void Dispose()
        {
            opened?.Session.Dispose();
            opened = null;
            looking.Dispose();
        }
    }
}
