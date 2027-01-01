using System.Windows;
using System.Windows.Controls;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static async Task TestLiveCollisions(MainWindow window, PetSettings profile)
    {
        static MenuItem Item(ItemsControl menu, string name) =>
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == name);
        static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static Image Sprite(MainWindow pet) => (Image)pet.FindName("PetImage");
        static double Feet(MainWindow pet) => Sprite(pet).PointToScreen(new Point(0, Sprite(pet).ActualHeight)).Y;
        var added = new List<MainWindow>();
        MainWindow Add(string name)
        {
            var before = Application.Current.Windows.OfType<MainWindow>().ToArray();
            Click(Item(Item(Item(window.ContextMenu, "Pets"), "Add pet"), name));
            var pet = Application.Current.Windows.OfType<MainWindow>().Except(before).Single();
            added.Add(pet);
            return pet;
        }

        var source = window.Actor;
        var area = source.WorkArea;
        var origin = new Point(area.Left + area.Width / 2, area.Bottom);
        bool enabled = profile.ThrowCollision;
        try
        {
            var middle = Add("Neuron");
            var last = Add("Eviling");
            await Task.Delay(260);
            var b = middle.Actor;
            var c = last.Actor;
            double spacing = Math.Min(Sprite(window).ActualWidth,
                Math.Min(Sprite(middle).ActualWidth, Sprite(last).ActualWidth)) * .29;
            Check(spacing > 0 && added.All(p => p.IsVisible && Sprite(p).Source != null &&
                p.Actor.WorkArea == area), "three live pets render on the same display");
            void Arrange()
            {
                b.Anchor = origin;
                c.Anchor = new Point(origin.X + spacing, origin.Y);
                source.DragTo(new Point(origin.X - spacing, origin.Y - 15));
            }
            profile.ThrowCollision = false;
            Arrange();
            source.PutDown(500, -100);
            await Task.Delay(160);
            Check(source.ThrowFlight?.Velocity.X > 0 && b.ThrowFlight == null && c.ThrowFlight == null,
                "disabled collisions let a live throw pass through both pets");

            profile.ThrowCollision = true;
            Arrange();
            await Task.Delay(80);
            Check(b.CanReceiveKnock && c.CanReceiveKnock, "both live targets are eligible for knockback");
            double baseline = Feet(last);
            source.PutDown(500, -100);
            bool rebound = false, firstHit = false, chain = false, airborne = false;
            for (int i = 0; i < 200; i++)
            {
                await Task.Delay(20);
                rebound |= source.ThrowFlight?.Velocity.X < 0;
                firstHit |= b.ThrowFlight?.Generation == 1;
                chain |= c.ThrowFlight?.Generation == 2;
                airborne |= c.Anchor.Y < origin.Y - 12 && Feet(last) < baseline - 12;
                if (source.ThrowFlight == null && b.ThrowFlight == null && c.ThrowFlight == null) break;
            }
            Check(rebound && firstHit, "live throw rebounds and transfers momentum to the second pet");
            Check(chain && airborne, "second pet knocks the third pet visibly into the air");
            Check(new[] { source, b, c }.All(m => m.ThrowFlight == null && m.CurrentOnGround),
                "all three live pets land after the chain");
        }
        finally
        {
            profile.ThrowCollision = enabled;
            foreach (var pet in added) Click(Item(Item(pet.ContextMenu, "Pets"), "Remove this pet"));
            source.Anchor = origin;
            source.Sit();
        }
        Check(added.All(p => !p.IsVisible) && profile.AdditionalCharacters.Count == 0,
            "removing both test pets clears the saved roster");
    }
}
