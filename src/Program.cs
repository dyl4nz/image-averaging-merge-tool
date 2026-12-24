// Image Merge: starts the local web server and shows a small control window.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ImageMerge
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            // a second copy would clear the first one's uploaded files
            var running = new Mutex(true, "ImageMergeRunning", out first);
            if (!first)
            {
                MessageBox.Show("Image Merge is already running. Look for its window on the taskbar.", "Image Merge");
                return;
            }
            Server server;
            try { server = new Server(8765); }
            catch (Exception e)
            {
                MessageBox.Show("Image Merge could not start: " + e.Message);
                return;
            }
            var local = "http://localhost:" + server.Port + "/";

            if (Array.IndexOf(args, "--headless") >= 0)
            {
                Console.WriteLine(local + "  code " + server.Code);
                Thread.Sleep(Timeout.Infinite);
            }

            Application.EnableVisualStyles();
            var form = new Form
            {
                Text = "Image Merge is running", ClientSize = new Size(420, 210), Font = new Font("Segoe UI", 9.5f),
                FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false, StartPosition = FormStartPosition.CenterScreen
            };
            var phone = server.Addresses();
            var info = new TextBox
            {
                Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, TabStop = false,
                Text = "On your phone (same Wi-Fi), open:\r\n" + (phone.Count > 0 ? string.Join("\r\n", phone.ToArray()) : "No network found.")
                    + "\r\n\r\nAccess code:  " + server.Code + "\r\n\r\nOr press Open, then \"Use on phone\" for a QR code.\r\nKeep this window open while you use it."
            };
            info.SetBounds(16, 14, 388, 140);
            var open = new Button { Text = "Open" };
            open.SetBounds(16, 164, 190, 32);
            var quit = new Button { Text = "Quit" };
            quit.SetBounds(214, 164, 190, 32);
            open.Click += (s, e) => Open(local);
            quit.Click += (s, e) => form.Close();
            form.Controls.AddRange(new Control[] { info, open, quit });
            form.AcceptButton = open;
            form.Shown += (s, e) => Open(local);
            Application.Run(form);
            GC.KeepAlive(running);
        }

        static void Open(string url)
        {
            try { Process.Start(url); }
            catch (Exception e) { MessageBox.Show("Open this address in your browser: " + url + "\r\n\r\n" + e.Message); }
        }
    }
}
