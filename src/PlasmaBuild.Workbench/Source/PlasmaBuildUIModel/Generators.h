// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <PlasmaBuildUIModel/CliCommands.h>

namespace PlasmaBuild::Workbench
{
    /// One generator as `plasmabuild generate list --json` reports it: the project files of an IDE, or a compilation
    /// database.
    struct GeneratorInfo
    {
        plUiString m_sId;          ///< the name the command line takes, such as vs2026
        plUiString m_sName;        ///< the name shown to people
        plUiString m_sKind;        ///< "ide", or "compilationDatabase"
        plUiString m_sDescription;
        plUiString m_sPlatform;    ///< the platform an IDE generator reads the rules for; empty when it takes the selection
        bool m_bAvailable = true;
        plUiString m_sUnavailableReason;
        plUiString m_sOpenFile;    ///< what an IDE opens, relative to the project; {name} is the workspace or target
        plUiString m_sStatusFile;  ///< a file every generation writes
        plUiArray<plUiString> m_Outputs;
        Cli::Arguments m_WorkspaceArguments; ///< with {name}, {platform}, {arch} and {configuration}
        Cli::Arguments m_TargetArguments;

        bool IsIde() const { return m_sKind == "ide"; }

        /// It writes for the platform, architecture and configuration picked in the top bar.
        bool UsesSelection() const;
    };

    /// What a generator runs for.
    struct GeneratorScope
    {
        plUiString m_sKind; ///< "workspace" or "target"
        plUiString m_sName;
        plUiString m_sPlatform;
        plUiString m_sArchitecture;
        plUiString m_sConfiguration;
    };

    /// Reads the generator list. Returns false when the text holds none, as with a CLI that has no `generate list`.
    bool ReadGenerators(plUiStringView sJson, plUiArray<GeneratorInfo>& out_generators);

    /// The generators every CLI has had, for one that cannot list them.
    void DefaultGenerators(plUiArray<GeneratorInfo>& out_generators);

    /// By id or by display name, which is what older settings stored.
    const GeneratorInfo* FindGenerator(const plUiArray<GeneratorInfo>& generators, plUiStringView sIdOrName);

    /// The arguments that run a generator. Empty when it cannot run for that kind of scope.
    Cli::Arguments GeneratorArguments(const GeneratorInfo& generator, const GeneratorScope& scope);

    /// A path pattern such as "{name}.slnx" for a workspace or target name.
    plUiString GeneratorPath(plUiStringView sPattern, plUiStringView sName);

    enum class GeneratedState
    {
        Missing,  ///< never generated
        Replaced, ///< another generator wrote the same file afterwards
        Stale,    ///< a rule file changed since
        Fresh,
    };

    /// How current generated files are. Times are in one unit, 0 for "never". uiFileTime is the write time of the
    /// generator's status file; uiOwnRun and uiOtherRun are when the Workbench last ran this generator and another
    /// one that writes the same file; uiNewestRule is the newest rule file.
    ///
    /// Generators leave a file alone when its content did not change, so a run counts as well as the write time.
    GeneratedState GetGeneratedState(std::uint64_t uiFileTime, std::uint64_t uiOwnRun, std::uint64_t uiOtherRun, std::uint64_t uiNewestRule);

    enum class GenerateStep
    {
        Waiting,
        Running,
        Done,
        Failed,
        Skipped, ///< the run was cancelled before it started
    };

    /// Several generators run one after another. One that fails does not stop the ones after it.
    class GenerateRun
    {
    public:
        struct Item
        {
            plUiString m_sGenerator;
            GenerateStep m_Step = GenerateStep::Waiting;
            plUiString m_sError;      ///< what the CLI said went wrong
            double m_fSeconds = 0.0; ///< how long it took
        };

        /// Starts a run of these generator ids; the first one is running afterwards.
        void Start(const plUiArray<plUiString>& generators);

        bool IsRunning() const { return m_uiCurrent < m_Items.size(); }
        const Item* Current() const { return IsRunning() ? &m_Items[m_uiCurrent] : nullptr; }
        const Item* Find(plUiStringView sGenerator) const;
        const plUiArray<Item>& GetItems() const { return m_Items; }
        std::uint32_t Count(GenerateStep step) const;

        /// A line the running generator printed. What it prints from the first error on is kept for its row.
        void AddOutput(plUiStringView sLine);

        /// The running generator ended after fSeconds. Returns true when another one is now running.
        bool Finish(bool bSuccess, double fSeconds);

        /// Ends the run: the running generator fails as cancelled and the waiting ones are skipped.
        void Cancel();

        /// "2 generated, 1 failed" once the run is over.
        plUiString Summary() const;

    private:
        /// How the last line ended: the console breaks long lines, and the pieces are put together again.
        enum class Wrap
        {
            None,
            AtSpace,
            InWord,
        };

        plUiArray<Item> m_Items;
        std::uint32_t m_uiCurrent = 0;
        plUiString m_sLastLine;
        Wrap m_Wrap = Wrap::None;
    };
}
