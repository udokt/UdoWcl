using Foundation;
using UIKit;

namespace UdoWcl.MobileApp;

// Apps built with the Xcode 27 SDK must adopt the UIScene lifecycle or they terminate at launch.
// Wired up via UIApplicationSceneManifest in Info.plist (UISceneDelegateClassName = SceneDelegate).
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
	public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
	{
		base.WillConnect(scene, session, connectionOptions);

		AppDelegate.ApplyStatusBarStyle();
	}
}
