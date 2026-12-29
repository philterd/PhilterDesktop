/*
 * Copyright 2026 Philterd, LLC
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using System.Drawing;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>The warning strip's text can be read, in its own colors, without covering anything.</summary>
    public sealed class WarningBannerTests
    {
        private static void AssertReadable(Form form, WarningBannerPanel banner)
        {
            Label label = Assert.IsType<Label>(Assert.Single(banner.Controls.Cast<Control>()));
            int needed = label.GetPreferredSize(new Size(label.Width, 0)).Height;
            Assert.True(label.Height >= needed && needed > 0, $"text needs {needed}px, has {label.Height}px");
            Assert.True(banner.DisplayRectangle.Contains(label.Bounds), $"label {label.Bounds} is cut off by {banner.Bounds}");
            Assert.True(banner.BackColor.R > 200 && banner.BackColor.B < banner.BackColor.R - 20, $"not amber: {banner.BackColor}");
            Assert.NotEqual(ModernTheme.Text, label.ForeColor);
            Assert.All(form.Controls.Cast<Control>().Where(c => c != banner),
                c => Assert.False(c.Bounds.IntersectsWith(banner.Bounds), $"covers {c.Name} at {c.Bounds}"));
        }

        [Theory]
        [InlineData("word")]
        [InlineData("text")]
        [InlineData("email")]
        [InlineData("pdf")]
        public void Previews_ShowTheWarning(string preview) => DpiLayoutTests.Sta(() =>
        {
            using Form form = preview switch
            {
                "word" => new WordRedactionPreviewForm(),
                "text" => new TextRedactionPreviewForm(),
                "email" => new EmailRedactionPreviewForm(),
                _ => new PdfRedactionPreviewForm()
            };
            if (!form.Controls.OfType<WarningBannerPanel>().Any())
            {
                WarningBanner.AddTo(form, PhEyeModel.UnavailableWarning); // the model is installed here
            }
            form.PerformLayout();
            WarningBannerPanel banner = Assert.Single(form.Controls.OfType<WarningBannerPanel>());
            AssertReadable(form, banner);
            Assert.Equal(0, banner.Top);

            WarningBanner.AddTo(form, "Another warning."); // as the PDF preview does for unreadable pages
            form.PerformLayout();
            Assert.All(form.Controls.OfType<WarningBannerPanel>(), b => AssertReadable(form, b));
        });

        [Theory]
        [InlineData(1000)]
        [InlineData(420)] // narrow enough to wrap
        public void ThemedAfterwards_AsInTheMainWindow_StaysReadable(int width) => DpiLayoutTests.Sta(() =>
        {
            using var form = new Form { ClientSize = new Size(width, 300) };
            form.Controls.Add(new ListView { Dock = DockStyle.Fill });
            form.Controls.Add(new ToolStrip());
            var banner = (WarningBannerPanel)WarningBanner.Create(PhEyeModel.UnavailableWarning);
            form.Controls.Add(banner);
            form.Controls.SetChildIndex(banner, 1);
            ModernTheme.Apply(form);
            form.PerformLayout();

            AssertReadable(form, banner);
            Assert.Equal(width < 500, banner.Controls[0].Height > banner.Controls[0].Font.Height * 2);
        });
    }
}
