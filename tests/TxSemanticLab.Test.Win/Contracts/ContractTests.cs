using System.Reflection;
using System.Runtime.Versioning;
using System.Xml.Linq;
using TxSemanticLab.App.Base;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.Core;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Contracts;

[TestClass]
public sealed class ContractTests
{
    [TestMethod]
    public async Task ConstructorInjection_UsesSuppliedStore_AndForwardsCancellationAndFailure()
    {
        var fake = new RecordingSettingsStore();
        var services = new ApplicationServices(fake);
        using var cancellation = new CancellationTokenSource();
        var options = await services.Startup.LoadOptionsAsync(cancellation.Token);
        Assert.AreSame(fake.Options, options);
        Assert.AreSame(fake, services.SettingsStore);
        Assert.AreEqual(cancellation.Token, fake.LastToken);
        fake.Failure = new SettingsStorageException("Synthetic failure", new IOException());
        var thrown = await Assert.ThrowsExactlyAsync<SettingsStorageException>(() => services.Startup.LoadOptionsAsync());
        Assert.AreSame(fake.Failure, thrown);
    }

    [TestMethod]
    public void QuestionOptions_AreImmutable_AndRetainSubmittedValues()
    {
        var current = new AppSettings();
        var request = new QueryRequest("Synthetic question", current);
        current = new AppSettings(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred, SearchEngine.Lucene);
        Assert.AreEqual(LlmModel.Qwen3, request.Options.Model);
        Assert.AreEqual(DevicePolicy.Cpu, request.Options.Device);
        Assert.AreEqual(SearchEngine.SQLite, request.Options.Search);
        Assert.AreNotSame(current, request.Options);
        Assert.IsTrue(typeof(AppSettings).GetProperties().All(property => property.SetMethod is null));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new AppSettings((LlmModel)99));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new AppSettings(device: (DevicePolicy)99));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new AppSettings(search: (SearchEngine)99));
        Assert.ThrowsExactly<ArgumentException>(() => new QueryRequest(" ", new AppSettings()));
    }

    [TestMethod]
    public void RdfContract_CopiesSlots_AndSourceContractRejectsInvalidLocations()
    {
        var slots = new Dictionary<string, string> { ["event"] = "synthetic" };
        var request = new RdfQueryRequest("approved-template", slots);
        slots["event"] = "changed";
        Assert.AreEqual("synthetic", request.Slots["event"]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new SourceReference("doc", "rev", "article", "synthetic.pdf", 0, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new SourceReference("doc", "rev", "article", "synthetic.pdf", 2, 1));
        Assert.ThrowsExactly<ArgumentException>(() => new SourceReference("", "rev", "article", "synthetic.pdf", 1, 1));
    }

    [TestMethod]
    public void ServiceContracts_AreAsynchronousAndCancellable_WithoutEngineTypes()
    {
        foreach (var contract in new[] { typeof(IDocumentSearchService), typeof(IRdfQueryService), typeof(ILlmService), typeof(ISettingsStore) })
        {
            Assert.IsTrue(contract.IsInterface);
            foreach (var method in contract.GetMethods())
            {
                Assert.IsTrue(typeof(Task).IsAssignableFrom(method.ReturnType), method.Name);
                var token = method.GetParameters().Last();
                Assert.AreEqual(typeof(CancellationToken), token.ParameterType);
                Assert.IsTrue(token.IsOptional);
            }
        }
    }

    [TestMethod]
    public void Architecture_PreservesFrameworksAndReferences_KeepsCoreIndependentOfUIAndAI_AndBaseIndependentOfUI()
    {
        var core = typeof(ApplicationIdentity).Assembly;
        var engine = typeof(StartupService).Assembly;
        Assert.AreEqual(".NETStandard,Version=v2.0", core.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName);
        Assert.AreEqual(".NETCoreApp,Version=v10.0", engine.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName);
        CollectionAssert.AreEquivalent(new[] { "netstandard" }, core.GetReferencedAssemblies().Select(name => name.Name!).ToArray());
        Assert.IsTrue(engine.GetReferencedAssemblies().All(name => name.Name == "TxSemanticLab.Core" || name.Name!.StartsWith("System.", StringComparison.Ordinal) || name.Name.StartsWith("UglyToad.PdfPig", StringComparison.Ordinal) || name.Name is "Microsoft.Data.Sqlite" or "Lucene.Net" or "Lucene.Net.Analysis.Common" or "dotNetRdf" or "Microsoft.ML.OnnxRuntimeGenAI" or "Microsoft.ML.OnnxRuntime"),
            "App.Base must not introduce UI or unapproved dependencies.");

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "TxSemanticLab.sln"))) root = root.Parent;
        Assert.IsNotNull(root, "Run architecture tests from the source checkout.");
        CheckProject(root.FullName, "src/TxSemanticLab.Core", "netstandard2.0");
        CheckProject(root.FullName, "src/TxSemanticLab.App.Base", "net10.0", "TxSemanticLab.Core");
        CheckProject(root.FullName, "src/TxSemanticLab.App.Win", "net10.0-windows", "TxSemanticLab.App.Base");
        CheckProject(root.FullName, "tests/TxSemanticLab.Test.Win", "net10.0-windows", "TxSemanticLab.App.Base", "TxSemanticLab.Core");
    }

    private static void CheckProject(string root, string folder, string framework, params string[] references)
    {
        var path = Path.Combine(root, folder, Path.GetFileName(folder) + ".csproj");
        var project = XDocument.Load(path);
        Assert.AreEqual(framework, project.Descendants("TargetFramework").Single().Value);
        CollectionAssert.AreEquivalent(references, project.Descendants("ProjectReference")
            .Select(node => Path.GetFileNameWithoutExtension(node.Attribute("Include")!.Value)).ToArray());
        if (folder.EndsWith(".Core", StringComparison.Ordinal))
            Assert.AreEqual(0, project.Descendants("PackageReference").Count());
    }

    private sealed class RecordingSettingsStore : ISettingsStore
    {
        public AppSettings Options { get; } = new(LlmModel.Phi4Mini);
        public CancellationToken LastToken { get; private set; }
        public Exception? Failure { get; set; }
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            return Failure is null ? Task.FromResult(Options) : Task.FromException<AppSettings>(Failure);
        }
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("This fake only exercises startup loading.");
    }
}
