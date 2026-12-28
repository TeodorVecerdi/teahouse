namespace Teahouse.Tests;

/// <summary>A home for the whole run. Whatever a test forgets to say, a line in the log for example, must never end up in the real one.</summary>
[SetUpFixture]
public sealed class Home {
    private string m_Folder = "";

    [OneTimeSetUp]
    public void Move_in() {
        m_Folder = Directory.CreateTempSubdirectory("teahouse-home-").FullName;
        Environment.SetEnvironmentVariable("TEAHOUSE_HOME", m_Folder);
    }

    [OneTimeTearDown]
    public void Move_out() {
        Directory.Delete(m_Folder, true);
    }
}
