using System.IO;
using System.Windows.Threading;
using LazyScan.Core;
using Xunit;

namespace LazyScan.App.Tests;

// The photo import as the app runs it: the Rust scanner and its corner model behind AppViewModel.ImportPhotos, on the SmartDoc
// frames of Tests/Fixtures/Pages.
public sealed class PhotoImportFlowTests
{
    [CornerModelFact]
    public void ThePagePhotosComeInAsPagesOfTheQueueAndTheCornerEditorIsAskedForTheOthers()
    {
        string profile = Directory.CreateTempSubdirectory("LazyScan-import-flow-").FullName;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string[] names = ["USERPROFILE", "APPDATA", "LOCALAPPDATA"];
            var before = names.Select(Environment.GetEnvironmentVariable).ToArray();
            Environment.SetEnvironmentVariable("USERPROFILE", profile);
            Environment.SetEnvironmentVariable("APPDATA", Path.Combine(profile, "AppData", "Roaming"));
            Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(profile, "AppData", "Local"));
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var model = new AppViewModel();
            try
            {
                model.StartTask(ScanTask.Document);
                model.Settings.DocumentMultiPage = true;
                model.SettingsEdited();
                int asked = 0;
                model.ReviewPhotoCorners = request =>
                {
                    asked++;
                    return new PhotoCornersAnswer(PhotoCornersChoice.UseCorners, request.Plan.Corners);
                };
                var photos = PageFixtures.All();
                var task = model.ImportPhotos(photos.Select(p => Path.Combine(PageFixtures.Folder, p.File)).ToList());
                var end = DateTime.UtcNow.AddSeconds(120);
                while (!task.IsCompleted)
                {
                    if (DateTime.UtcNow > end) throw new TimeoutException("The import did not finish.");
                    dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Thread.Sleep(20);
                }
                task.GetAwaiter().GetResult();
                Assert.Empty(model.ErrorMessage ?? "");
                Assert.Equal(photos.Count, model.ScannedPages.Count);
                Assert.All(model.ScannedPages, item => Assert.Equal(PageSource.Photo, item.Page.Source));
                Assert.All(model.ScannedPages, item => Assert.NotNull(item.Page.Geometry));
                Assert.True(asked < photos.Count, "The corner model should place most of the pages without asking.");
            }
            catch (Exception e) { failure = e; }
            finally
            {
                model.Shutdown();
                for (int i = 0; i < names.Length; i++) Environment.SetEnvironmentVariable(names[i], before[i]);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Directory.Delete(profile, recursive: true); }
        catch (IOException) { }
        if (failure is not null) throw new Exception("The photo import failed.", failure);
    }
}
