using Microsoft.EntityFrameworkCore;
using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using OpenQotd.Core.Configs.Entities;
using OpenQotd.Core.Exceptions;
using OpenQotd.Core.Questions.Entities;
using OpenQotd.Core.Database;
using OpenQotd.Core.Presets.Entities;
using OpenQotd.Core.Helpers;

namespace OpenQotd.Core.QotdSending.Sender
{
    /// <summary>
    /// Data required to send a QOTD to a guild.
    /// </summary>
    internal struct SendQotdData
    {
        public Config config;
        public DiscordGuild guild;

        public DateTime? previousLastSentTimestamp;
        public Notices.Api.Notice? latestAvailableNotice;

        public readonly string QotdTitle => config.QotdTitleText;
        public readonly string QotdShorthand => config.QotdShorthandText;
        public readonly string SuggestCommand => config.IsDefaultProfile ? "/qotd" : $"/suggest for:{QotdTitle}";

        private DiscordChannel? _qotdChannel;

        /// <exception cref="QotdChannelNotFoundException"></exception>
        public async Task<DiscordChannel> GetQotdChannelAsync()
        {
            if (_qotdChannel is not null)
                return _qotdChannel;

            try
            {
                _qotdChannel = await guild.GetChannelAsync(config.QotdChannelId);
            }
            catch (NotFoundException)
            {
                throw new QotdChannelNotFoundException();
            }
            return _qotdChannel;
        }
    }

    /// <summary>
    /// Provides helper methods for managing and sending QOTD messages.
    /// </summary>
    internal class Helpers
    {
        /// <summary>
        /// Selects a random accepted question from the database for the specified guild.
        /// </summary>
        public static async Task<Question?> GetRandomQotd(Config config)
        {
            Question[] questions;
            using (AppDbContext dbContext = new())
            {
                questions = await dbContext.Questions
                    .Where(q => q.ConfigId == config.Id && q.Type == QuestionType.Accepted)
                    .ToArrayAsync();
            }

            if (questions.Length == 0)
                return null;

            return questions[Random.Shared.Next(questions.Length)];
        }
        /// <summary>
        /// Selects a random preset index from the available presets that has not been marked as used.
        /// </summary>
        /// <remarks>This method ensures that the returned preset index is not already marked as used in
        /// the provided list. If all presets are marked as used, the method will attempt to find an unused preset up to
        /// a predefined limit (time-to-live). If the limit is reached, an exception is thrown to prevent an infinite
        /// loop.</remarks>
        /// <param name="presetSents">A list of <see cref="PresetSent"/> objects, each representing a preset that has already been used.</param>
        /// <returns>An integer representing the index of a randomly selected preset that has not been used.</returns>
        /// <exception cref="Exception">Thrown if the method fails to find an unused preset within a reasonable number of attempts.</exception>
        public static int GetRandomPreset(List<PresetSent> presetSents)
        {
            bool[] isPresetUsed = new bool[Presets.Api.Presets.Length];
            foreach (PresetSent ps in presetSents)
            {
                isPresetUsed[ps.PresetIndex] = true;
            }

            int index;
            int timeToLive = 0x1_000_000;
            do
            {
                index = Random.Shared.Next(Presets.Api.Presets.Length);
                timeToLive--;
            }
            while (isPresetUsed[index] && timeToLive > 0);

            if (timeToLive == 0)
            {
                throw new Exception("Time to live has expired (endless loop?)");
            }

            return index;
        }

        public static void AddButtonsIfEnabled(Config config, Question? question, DiscordMessageBuilder messageBuilder)
        {
            List<DiscordButtonComponent> buttons = [];

            if (question is not null && question.Notes is not null)
                buttons.Add(new(DiscordButtonStyle.Primary, $"show-qotd-notes/{config.ProfileId}/{question.GuildDependentId}", "Show More"));

            if (config.EnableSuggestions)
                buttons.Add(new(DiscordButtonStyle.Secondary, $"suggest-qotd/{config.ProfileId}", $"Suggest a new {config.QotdShorthandText}"));
                
            if (config.EnableQotdShowInfoButton)
                buttons.Add(new(DiscordButtonStyle.Secondary, $"show-general-info/{config.ProfileId}/{question?.GuildDependentId ?? -1}", "𝐢"));

            messageBuilder.AddActionRowComponent(buttons);
        }

        public static async Task PinMessageIfEnabled(SendQotdData d, DiscordMessage sentMessage)
        {
            if (d.config.QotdPinMessageOption == Config.PinMessageOption.Disabled)
                return;

            DiscordChannel qotdChannel = await d.GetQotdChannelAsync();

            if (d.config.QotdPinMessageOption == Config.PinMessageOption.PinMessageAndUnpinPrevious)
            {
                DiscordMessage? oldSentMessage = null;
                if (d.config.LastQotdMessageId != null)
                {
                    SendOperation.EnterStage("fetch previous message");
                    try
                    {
                        oldSentMessage = await qotdChannel.GetMessageAsync(d.config.LastQotdMessageId.Value);
                    }
                    catch (NotFoundException)
                    {
                        oldSentMessage = null;
                    }
                }

                if (oldSentMessage is not null)
                {
                    SendOperation.EnterStage("unpin previous message");
                    await Core.Helpers.General.RetryOnRateLimitAsync(() => oldSentMessage.UnpinAsync(), "QotdSenderHelper.PinMessageIfEnabled UnpinAsync");
                }
            }

            SendOperation.EnterStage("pin message");
            await Core.Helpers.General.RetryOnRateLimitAsync(() => sentMessage.PinAsync(), "QotdSenderHelper.PinMessageIfEnabled PinAsync");
        }

        public static async Task CreateThreadIfEnabled(SendQotdData d, DiscordMessage sentMessage, int? sentQuestionsCount)
        {
            if (!d.config.EnableQotdCreateThread)
                return;

            SendOperation.EnterStage("create thread");
            await Core.Helpers.General.RetryOnRateLimitAsync(() => sentMessage.CreateThreadAsync(
                $"{d.QotdShorthand}{(sentQuestionsCount is null ? "" : $" #{sentQuestionsCount}")} Discussion ({DateTime.UtcNow:yyyy-MM-dd})", 
                DiscordAutoArchiveDuration.Day, reason: $"Automatic {d.QotdShorthand} thread"), "QotdSenderHelper.CreateThreadIfEnabled CreateThreadAsync");
        }

        public static async Task AddPingRoleIfEnabledAndExistent(SendQotdData d, DiscordMessageBuilder builder)
        { 
            if (d.config.QotdPingRoleId == null)
            {
                return;
            }

            DiscordRole? pingRole;
            try
            {
                pingRole = await d.guild.GetRoleAsync(d.config.QotdPingRoleId.Value);
            }
            catch (NotFoundException)
            {
                await (await d.GetQotdChannelAsync()).SendMessageAsync(
                    GenericEmbeds.Warning($"{d.QotdShorthand} ping role is set, but not found.\n\n" +
                    "*It can be set using `/config set qotd_ping_role [channel]`, or unset using `/config reset qotd_ping_role`.*")
                    );
                return;
            }

            builder.WithContent(pingRole.Mention);
            builder.WithAllowedMention(new RoleMention(pingRole));
        }
    }
}
